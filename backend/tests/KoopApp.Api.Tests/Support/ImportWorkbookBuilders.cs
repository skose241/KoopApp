using ClosedXML.Excel;

namespace KoopApp.Api.TestSupport;

internal static class CellWriter
{
    /// <summary>string -> metin, sayı -> sayı, DateTime -> tarih hücresi (gerçek dosyalardaki karışık biçimleri sınamak için).</summary>
    public static void Write(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                break;
            case string s:
                cell.SetValue(s);
                break;
            case DateTime d:
                cell.SetValue(d);
                break;
            case int i:
                cell.SetValue(i);
                break;
            case decimal m:
                cell.SetValue((double)m);
                break;
            case double dbl:
                cell.SetValue(dbl);
                break;
            default:
                throw new ArgumentException($"Desteklenmeyen hücre türü: {value.GetType()}");
        }
    }
}

/// <summary>
/// Testler için "Sozlesme_ve_Fiyatlar" .xlsx dosyasını bellekte üretir: üstte başlık/not satırları, güncel fiyat tablosu, boş satırlar,
/// ay sütunlu fiyat değişim tablosu (örnek dosyanın düzeni). Tüm veriler uydurmadır.
/// </summary>
public sealed class PriceWorkbookBuilder
{
    public static readonly string[] CurrentHeaders =
        ["Hizmet / Ürün Adı", "Ölçü Birimi", "Güncel Birim Fiyat (₺)", "Sözleşmeli Firma", "Geçerlilik Başlangıcı", "Dönem / Kural Durumu"];

    public string SheetName { get; set; } = "Sozlesme_ve_Fiyatlar";

    public string[] Headers { get; set; } = CurrentHeaders;

    public List<object?[]> CurrentRows { get; } = [];

    public string[]? MonthHeaders { get; set; }

    public List<object?[]> HistoryRows { get; } = [];

    /// <summary>Güncel tablo satırı: ad, birim, fiyat, firma, başlangıç (metin ya da DateTime).</summary>
    public PriceWorkbookBuilder AddCurrent(string name, string unit, object price, string? firm, object start)
    {
        CurrentRows.Add([name, unit, price, firm, start, "Aktif"]);
        return this;
    }

    /// <summary>Geçmiş tablosu satırı: etiket + her ay sütunu için fiyat (MonthHeaders sırasıyla).</summary>
    public PriceWorkbookBuilder AddHistory(string label, params object?[] prices)
    {
        HistoryRows.Add([label, .. prices]);
        return this;
    }

    public byte[] Build()
    {
        using var workbook = new XLWorkbook();
        workbook.AddWorksheet("Kapak").Cell(1, 1).Value = "Başka sayfa";
        var sheet = workbook.AddWorksheet(SheetName);
        sheet.Cell(1, 1).Value = "BAŞLIK SATIRI";
        sheet.Cell(2, 1).Value = "Not satırı";

        var row = 4;
        if (CurrentRows.Count > 0 || MonthHeaders is null)
        {
            for (var c = 0; c < Headers.Length; c++)
            {
                sheet.Cell(row, c + 1).Value = Headers[c];
            }

            foreach (var r in CurrentRows)
            {
                row++;
                for (var c = 0; c < r.Length; c++)
                {
                    CellWriter.Write(sheet.Cell(row, c + 1), r[c]);
                }
            }

            row += 3; // iki boş satır
        }

        if (MonthHeaders is not null)
        {
            sheet.Cell(row, 1).Value = "SON AYLIK FİYAT DEĞİŞİM TABLOSU";
            row++;
            sheet.Cell(row, 1).Value = "Hizmet / Ürün";
            for (var c = 0; c < MonthHeaders.Length; c++)
            {
                sheet.Cell(row, c + 2).Value = MonthHeaders[c];
            }

            foreach (var r in HistoryRows)
            {
                row++;
                for (var c = 0; c < r.Length; c++)
                {
                    CellWriter.Write(sheet.Cell(row, c + 1), r[c]);
                }
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}

/// <summary>Testler için "Gunluk_Sut_Kayitlari" .xlsx dosyasını bellekte üretir (örnek dosyanın sütun düzeni; başlık 4. satırda). Tüm veriler uydurmadır.</summary>
public sealed class MilkWorkbookBuilder
{
    public static readonly string[] DefaultHeaders =
    [
        "Kayıt ID", "Tarih", "Vardiya", "Üye Kodu", "Çiftçi Adı Soyadı", "Miktar (kg)", "Birim Fiyat (₺)", "Tutar (₺)", "Giriş Kaynağı", "İşlemi Yapan Çalışan",
    ];

    public string SheetName { get; set; } = "Gunluk_Sut_Kayitlari";

    public string[] Headers { get; set; } = DefaultHeaders;

    public List<object?[]> Rows { get; } = [];

    private int _seq = 1000;

    /// <summary>Tarih: "01.11.2026" metni ya da DateTime. Miktar: sayı ya da metin.</summary>
    public MilkWorkbookBuilder Add(object date, string shift, string memberCode, object quantity, string worker = "Test Çalışan (Süt/Saha)")
    {
        Rows.Add([$"SUT-{++_seq}", date, shift, memberCode, "Uydurma Ad", quantity, null, null, "MANUEL_CALISAN", worker]);
        return this;
    }

    public byte[] Build()
    {
        using var workbook = new XLWorkbook();
        workbook.AddWorksheet("Kapak").Cell(1, 1).Value = "Başka sayfa";
        var sheet = workbook.AddWorksheet(SheetName);
        sheet.Cell(1, 1).Value = "GÜNLÜK SÜT TOPLAMA KAYITLARI";
        sheet.Cell(2, 1).Value = "Not satırı";
        for (var c = 0; c < Headers.Length; c++)
        {
            sheet.Cell(4, c + 1).Value = Headers[c];
        }

        for (var r = 0; r < Rows.Count; r++)
        {
            for (var c = 0; c < Rows[r].Length; c++)
            {
                CellWriter.Write(sheet.Cell(5 + r, c + 1), Rows[r][c]);
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
