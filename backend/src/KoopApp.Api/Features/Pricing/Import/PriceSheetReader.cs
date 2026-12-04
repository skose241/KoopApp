using System.Globalization;
using ClosedXML.Excel;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Imports;

namespace KoopApp.Api.Features.Pricing.Import;

/// <summary>
/// "Sozlesme_ve_Fiyatlar" sayfasını okur. Sayfada İKİ tablo olabilir: (1) güncel fiyat tablosu (ürün, birim, fiyat, firma, geçerlilik başlangıcı),
/// (2) aylık fiyat değişim (geçmiş) tablosu: satır = ürün, sütun = ay ("Haziran 2026"), hücre = o ayın 1'inden geçerli fiyat.
/// Başlık satırları ve sütunlar İÇERİKTEN (başlık metnine göre) bulunur; üstteki başlık/not satırları ve sıra önemsizdir.
/// </summary>
internal static class PriceSheetReader
{
    public const string PreferredSheetName = "Sozlesme_ve_Fiyatlar";

    private enum Col { Name, Unit, Price, Firm, Start, Category, Code, Ignored }

    private static readonly Dictionary<string, Col> Known = new()
    {
        [ExcelSupport.Key("Hizmet / Ürün Adı")] = Col.Name,
        [ExcelSupport.Key("Ürün Adı")] = Col.Name,
        [ExcelSupport.Key("Ürün")] = Col.Name,
        [ExcelSupport.Key("Ölçü Birimi")] = Col.Unit,
        [ExcelSupport.Key("Birim")] = Col.Unit,
        [ExcelSupport.Key("Güncel Birim Fiyat (₺)")] = Col.Price,
        [ExcelSupport.Key("Birim Fiyat (₺)")] = Col.Price,
        [ExcelSupport.Key("Birim Fiyat")] = Col.Price,
        [ExcelSupport.Key("Fiyat")] = Col.Price,
        [ExcelSupport.Key("Sözleşmeli Firma")] = Col.Firm,
        [ExcelSupport.Key("Firma")] = Col.Firm,
        [ExcelSupport.Key("Geçerlilik Başlangıcı")] = Col.Start,
        [ExcelSupport.Key("Geçerlilik Başlangıç Tarihi")] = Col.Start,
        [ExcelSupport.Key("Başlangıç Tarihi")] = Col.Start,
        [ExcelSupport.Key("Kategori")] = Col.Category,
        [ExcelSupport.Key("Ürün Kodu")] = Col.Code,
        [ExcelSupport.Key("Dönem / Kural Durumu")] = Col.Ignored,
    };

    private static readonly Col[] Required = [Col.Name, Col.Unit, Col.Price, Col.Start];

    private static readonly string RequiredNames = "Hizmet / Ürün Adı, Ölçü Birimi, Güncel Birim Fiyat (₺), Geçerlilik Başlangıcı";

    private static readonly Dictionary<string, int> MonthNames = new()
    {
        ["ocak"] = 1, ["subat"] = 2, ["mart"] = 3, ["nisan"] = 4, ["mayis"] = 5, ["haziran"] = 6,
        ["temmuz"] = 7, ["agustos"] = 8, ["eylul"] = 9, ["ekim"] = 10, ["kasim"] = 11, ["aralik"] = 12,
    };

    public static RawPriceSheet Read(Stream content)
    {
        using var workbook = ExcelSupport.Open(content, PriceImportOptions.MaxRows);
        var sheet = FindSheet(workbook);

        var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;
        var lastColumn = sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0;

        var current = new List<RawCurrentPriceRow>();
        var history = new List<RawHistoryRow>();
        Dictionary<Col, int>? currentColumns = null;
        List<(int Column, DateOnly Date)>? monthColumns = null;

        for (var row = 1; row <= lastRow; row++)
        {
            if (ExcelSupport.IsBlankRow(sheet, row, lastColumn))
            {
                // Boş satır tabloyu bitirir (iki tablo arasında boş satırlar olur).
                currentColumns = null;
                monthColumns = null;
                continue;
            }

            // Başlık satırı mı? (Tablonun ortasında yeni başlık görülürse yeni tablo başlar.)
            if (TryCurrentHeader(sheet, row, lastColumn) is { } headerColumns)
            {
                currentColumns = headerColumns;
                monthColumns = null;
                continue;
            }

            // Güncel fiyat tablosunun İÇİNDE ay başlığı aranmaz: oradaki "01.11.2026" gibi başlangıç tarihleri ay sanılmasın.
            if (currentColumns is null && TryMonthHeader(sheet, row, lastColumn) is { Count: > 0 } months)
            {
                monthColumns = months;
                currentColumns = null;
                continue;
            }

            if (currentColumns is not null)
            {
                string Get(Col c) => currentColumns.TryGetValue(c, out var col) ? ExcelSupport.Text(sheet.Cell(row, col)) : string.Empty;
                if (current.Count + history.Count >= PriceImportOptions.MaxRows)
                {
                    throw new BadRequestException($"Dosyada en fazla {PriceImportOptions.MaxRows} fiyat satırı olabilir.");
                }

                current.Add(new RawCurrentPriceRow(row, Get(Col.Name), Get(Col.Unit), Get(Col.Price), Get(Col.Firm), Get(Col.Start), Get(Col.Category), Get(Col.Code)));
            }
            else if (monthColumns is not null)
            {
                if (current.Count + history.Count >= PriceImportOptions.MaxRows)
                {
                    throw new BadRequestException($"Dosyada en fazla {PriceImportOptions.MaxRows} fiyat satırı olabilir.");
                }

                var cells = new List<(DateOnly, string)>();
                foreach (var (column, date) in monthColumns)
                {
                    var text = ExcelSupport.Text(sheet.Cell(row, column));
                    if (text.Length > 0)
                    {
                        cells.Add((date, text));
                    }
                }

                // Etiket sütunu: tablonun ilk sütunu (başlık satırında ay olmayan ilk dolu hücrenin sütunu değil, sabit 1. sütun);
                // satırın etiketi boşsa satır okunur ama "ürün adı boş" hatası verir.
                history.Add(new RawHistoryRow(row, ExcelSupport.Text(sheet.Cell(row, 1)), cells));
            }
        }

        if (current.Count == 0 && history.Count == 0)
        {
            throw new BadRequestException(
                $"Fiyat tablosu bulunamadı. Beklenen başlıklar: {RequiredNames} (isteğe bağlı: Sözleşmeli Firma) ya da ay başlıklı (ör. Kasım 2026) fiyat değişim tablosu.");
        }

        return new RawPriceSheet(current, history);
    }

    private static IXLWorksheet FindSheet(XLWorkbook workbook)
    {
        var preferred = ExcelSupport.Key(PreferredSheetName);
        var named = workbook.Worksheets.FirstOrDefault(w => ExcelSupport.Key(w.Name) == preferred);
        if (named is not null)
        {
            return named;
        }

        // Adlı sayfa yoksa: fiyat tablosu başlığını içeren ilk sayfa.
        foreach (var sheet in workbook.Worksheets)
        {
            var lastRow = Math.Min(sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0, 60);
            var lastColumn = sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0;
            for (var row = 1; row <= lastRow; row++)
            {
                if (TryCurrentHeader(sheet, row, lastColumn) is not null)
                {
                    return sheet;
                }
            }
        }

        throw new BadRequestException($"'{PreferredSheetName}' sayfası ya da fiyat tablosu başlıkları ({RequiredNames}) bulunamadı.");
    }

    private static Dictionary<Col, int>? TryCurrentHeader(IXLWorksheet sheet, int row, int lastColumn)
    {
        var columns = new Dictionary<Col, int>();
        for (var col = 1; col <= lastColumn; col++)
        {
            var text = ExcelSupport.Text(sheet.Cell(row, col));
            if (text.Length > 0 && Known.TryGetValue(ExcelSupport.Key(text), out var column) && column != Col.Ignored && !columns.ContainsKey(column))
            {
                columns[column] = col; // aynı başlık iki kez varsa ilki geçerli
            }
        }

        return Required.All(columns.ContainsKey) ? columns : null;
    }

    private static List<(int Column, DateOnly Date)>? TryMonthHeader(IXLWorksheet sheet, int row, int lastColumn)
    {
        // Başlık satırında (ilk sütun hariç) dolu her hücre bir ay olmalı; aksi halde bu bir veri satırıdır (sayılar/metinler ay sayılmaz).
        var months = new List<(int, DateOnly)>();
        for (var col = 2; col <= lastColumn; col++)
        {
            var text = ExcelSupport.Text(sheet.Cell(row, col));
            if (text.Length == 0)
            {
                continue;
            }

            if (!TryParseMonth(text, out var date))
            {
                return null;
            }

            months.Add((col, date));
        }

        return months;
    }

    /// <summary>"Haziran 2026", "2026-06", "06.2026", "06/2026" ya da tam tarih (hücre tarih biçimliyse) -> fiyatın geçerli olacağı gün (ayın 1'i; tam tarihse o gün).</summary>
    internal static bool TryParseMonth(string text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var t = text.Trim();
        if (ExcelSupport.TryParseDate(t, out date))
        {
            return true;
        }

        var words = ExcelSupport.Words(t);
        if (words.Length == 2 && MonthNames.TryGetValue(words[0], out var m) && int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 2000 and <= 2100)
        {
            date = new DateOnly(y, m, 1);
            return true;
        }

        if (DateTime.TryParseExact(t, ["yyyy-MM", "MM.yyyy", "M.yyyy", "MM/yyyy", "M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
            && dt.Year is >= 2000 and <= 2100)
        {
            date = new DateOnly(dt.Year, dt.Month, 1);
            return true;
        }

        return false;
    }
}
