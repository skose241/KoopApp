using ClosedXML.Excel;

namespace KoopApp.Api.TestSupport;

/// <summary>Testler için üye listesi .xlsx dosyasını bellekte üretir (repoda ikili dosya tutulmaz). Tüm veriler uydurmadır.</summary>
public sealed class MemberWorkbookBuilder
{
    public static readonly string[] DefaultHeaders =
        ["Üye Kodu", "TC Kimlik No", "Adı Soyadı", "Cep Telefonu", "Mahalle / Mevki", "Hesap Durumu", "Önceki Dönem Devir Borcu (₺)"];

    public string SheetName { get; set; } = "Ciftci_Uye_Listesi";

    /// <summary>Başlık satırının üstünde bırakılacak not satırı sayısı (örnek dosyada 3).</summary>
    public int NoteRowsAbove { get; set; } = 3;

    public string[] Headers { get; set; } = DefaultHeaders;

    public List<string?[]> Rows { get; } = [];

    /// <summary>Satırı Headers sırasına göre verir (varsayılan başlıklarla 7 değer).</summary>
    public MemberWorkbookBuilder Add(params string?[] cells)
    {
        Rows.Add(cells);
        return this;
    }

    /// <summary>Varsayılan başlıklarla tek bir üye satırı.</summary>
    public MemberWorkbookBuilder AddMember(string code, string nationalId, string name, string phone, string neighborhood = "Merkez", string balance = "0")
        => Add(code, nationalId, name, phone, neighborhood, "Aktif", balance);

    public byte[] Build()
    {
        using var workbook = new XLWorkbook();
        workbook.AddWorksheet("Kapak").Cell(1, 1).Value = "Başka sayfa";
        var sheet = workbook.AddWorksheet(SheetName);
        for (var i = 1; i <= NoteRowsAbove; i++)
        {
            sheet.Cell(i, 1).Value = $"Not satırı {i}";
        }

        var headerRow = NoteRowsAbove + 1;
        for (var c = 0; c < Headers.Length; c++)
        {
            sheet.Cell(headerRow, c + 1).Value = Headers[c];
        }

        for (var r = 0; r < Rows.Count; r++)
        {
            for (var c = 0; c < Rows[r].Length; c++)
            {
                var value = Rows[r][c];
                if (value is not null)
                {
                    // Her şey metin olarak yazılır (TC/telefon gerçek dosyalarda da çoğunlukla metindir).
                    sheet.Cell(headerRow + 1 + r, c + 1).SetValue(value);
                }
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
