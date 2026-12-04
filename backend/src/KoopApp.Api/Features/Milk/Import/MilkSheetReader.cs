using ClosedXML.Excel;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Imports;

namespace KoopApp.Api.Features.Milk.Import;

/// <summary>
/// "Gunluk_Sut_Kayitlari" sayfasını okur: başlık satırını ve sütunları İÇERİKTEN (başlık metnine göre) bulur;
/// "Çiftçi Adı Soyadı", fiyat, tutar ve giriş kaynağı sütunları OKUNMAZ (kişisel veri/hesaplanan değer sisteme alınmaz).
/// </summary>
internal static class MilkSheetReader
{
    public const string PreferredSheetName = "Gunluk_Sut_Kayitlari";
    private const int HeaderSearchRows = 30;

    private enum Col { Date, Shift, MemberCode, Quantity, Worker, RecordId, Ignored }

    private static readonly Dictionary<string, Col> Known = new()
    {
        [ExcelSupport.Key("Tarih")] = Col.Date,
        [ExcelSupport.Key("Vardiya")] = Col.Shift,
        [ExcelSupport.Key("Üye Kodu")] = Col.MemberCode,
        [ExcelSupport.Key("Miktar (kg)")] = Col.Quantity,
        [ExcelSupport.Key("Miktar")] = Col.Quantity,
        [ExcelSupport.Key("İşlemi Yapan Çalışan")] = Col.Worker,
        [ExcelSupport.Key("Giren Çalışan")] = Col.Worker,
        [ExcelSupport.Key("Kayıt ID")] = Col.RecordId,
        [ExcelSupport.Key("Çiftçi Adı Soyadı")] = Col.Ignored,
        [ExcelSupport.Key("Birim Fiyat (₺)")] = Col.Ignored,
        [ExcelSupport.Key("Tutar (₺)")] = Col.Ignored,
        [ExcelSupport.Key("Giriş Kaynağı")] = Col.Ignored,
    };

    private static readonly (Col Column, string Name)[] Required =
        [(Col.Date, "Tarih"), (Col.Shift, "Vardiya"), (Col.MemberCode, "Üye Kodu"), (Col.Quantity, "Miktar (kg)")];

    private static string RequiredNames => string.Join(", ", Required.Select(r => r.Name));

    private sealed record Header(IXLWorksheet Sheet, int Row, Dictionary<Col, int> Columns, bool Complete, int Recognized);

    public static IReadOnlyList<RawMilkRow> Read(Stream content)
    {
        using var workbook = ExcelSupport.Open(content, MilkImportOptions.MaxRows);

        var preferred = ExcelSupport.Key(PreferredSheetName);
        var headers = workbook.Worksheets.Select(FindHeader).Where(h => h is not null).Select(h => h!).ToList();
        var namedExists = workbook.Worksheets.Any(w => ExcelSupport.Key(w.Name) == preferred);
        var header = headers.FirstOrDefault(h => ExcelSupport.Key(h.Sheet.Name) == preferred)
                     ?? (namedExists ? null : headers.FirstOrDefault(h => h.Complete));

        if (header is null)
        {
            throw new BadRequestException(namedExists
                ? $"'{PreferredSheetName}' sayfasında başlık satırı bulunamadı. Beklenen başlıklar: {RequiredNames}."
                : $"'{PreferredSheetName}' sayfası ya da başlıkları ({RequiredNames}) içeren bir sayfa bulunamadı.");
        }

        if (!header.Complete)
        {
            var missing = Required.Where(r => !header.Columns.ContainsKey(r.Column)).Select(r => r.Name);
            throw new BadRequestException($"Zorunlu sütun başlıkları eksik: {string.Join(", ", missing)}. (Sayfa: {header.Sheet.Name}, başlık satırı: {header.Row})");
        }

        var sheet = header.Sheet;
        var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? header.Row;
        var rows = new List<RawMilkRow>();

        string Get(int row, Col column) => header.Columns.TryGetValue(column, out var col) ? ExcelSupport.Text(sheet.Cell(row, col)) : string.Empty;

        for (var row = header.Row + 1; row <= lastRow; row++)
        {
            var raw = new RawMilkRow(row, Get(row, Col.Date), Get(row, Col.Shift), Get(row, Col.MemberCode), Get(row, Col.Quantity), Get(row, Col.Worker), Get(row, Col.RecordId));

            // Tamamen boş satırlar atlanır (yok sayılan sütunlar bu kararı etkilemez).
            if (raw.Date.Length + raw.Shift.Length + raw.MemberCode.Length + raw.Quantity.Length + raw.Worker.Length + raw.RecordId.Length == 0)
            {
                continue;
            }

            if (rows.Count >= MilkImportOptions.MaxRows)
            {
                throw new BadRequestException($"Dosyada en fazla {MilkImportOptions.MaxRows} satır olabilir. Daha büyük veriyi aylara bölerek yükleyin.");
            }

            rows.Add(raw);
        }

        return rows;
    }

    private static Header? FindHeader(IXLWorksheet sheet)
    {
        var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;
        var lastColumn = sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0;
        Header? best = null;

        for (var row = 1; row <= Math.Min(lastRow, HeaderSearchRows); row++)
        {
            var columns = new Dictionary<Col, int>();
            for (var col = 1; col <= lastColumn; col++)
            {
                var text = ExcelSupport.Text(sheet.Cell(row, col));
                if (text.Length > 0 && Known.TryGetValue(ExcelSupport.Key(text), out var column) && !columns.ContainsKey(column))
                {
                    columns[column] = col; // aynı başlık iki kez varsa ilki geçerli
                }
            }

            if (columns.Count == 0 || (best is not null && columns.Count <= best.Recognized))
            {
                continue;
            }

            best = new Header(sheet, row, columns, Required.All(r => columns.ContainsKey(r.Column)), columns.Count);
        }

        return best;
    }
}
