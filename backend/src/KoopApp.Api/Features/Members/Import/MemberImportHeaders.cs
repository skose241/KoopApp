using System.Text;

namespace KoopApp.Api.Features.Members.Import;

internal enum MemberImportColumn
{
    Code,
    NationalId,
    FullName,
    Phone,
    Neighborhood,
    Balance,
    Ignored,
}

internal static class MemberImportHeaders
{
    /// <summary>Sütun başlığı (normalize edilmiş) -> sütun. Birden fazla yazım kabul edilebilir.</summary>
    private static readonly Dictionary<string, MemberImportColumn> Known = new()
    {
        [Normalize("Üye Kodu")] = MemberImportColumn.Code,
        [Normalize("TC Kimlik No")] = MemberImportColumn.NationalId,
        [Normalize("Adı Soyadı")] = MemberImportColumn.FullName,
        [Normalize("Cep Telefonu")] = MemberImportColumn.Phone,
        [Normalize("Mahalle / Mevki")] = MemberImportColumn.Neighborhood,
        [Normalize("Önceki Dönem Devir Borcu (₺)")] = MemberImportColumn.Balance,
        // Sistem durumu: yeni sistemde her üye "aktivasyon bekliyor" başlar; bu sütun bilerek yok sayılır.
        [Normalize("Hesap Durumu")] = MemberImportColumn.Ignored,
    };

    /// <summary>Zorunlu sütunlar (kullanıcıya gösterilen ad). Mahalle isteğe bağlıdır.</summary>
    // Devir borcu zorunlu: sütun yanlışlıkla eksikse tüm bakiyeler sessizce 0 olurdu; mali veride bu kabul edilemez.
    public static readonly IReadOnlyList<(MemberImportColumn Column, string DisplayName)> Required =
    [
        (MemberImportColumn.Code, "Üye Kodu"),
        (MemberImportColumn.NationalId, "TC Kimlik No"),
        (MemberImportColumn.FullName, "Adı Soyadı"),
        (MemberImportColumn.Phone, "Cep Telefonu"),
        (MemberImportColumn.Balance, "Önceki Dönem Devir Borcu (₺)"),
    ];

    public static bool TryMatch(string? header, out MemberImportColumn column)
    {
        column = default;
        return !string.IsNullOrWhiteSpace(header) && Known.TryGetValue(Normalize(header), out column);
    }

    /// <summary>
    /// Başlığı karşılaştırma biçimine indirger: Türkçe harfler ASCII'ye (İ/ı/I/i hepsi "i"), büyük/küçük harf ve
    /// harf/rakam dışındaki her şey (boşluk, "/", parantez, ₺) atılır.
    /// </summary>
    // Neden ToLower yerine elle eşleme: İ/ı kültüre göre farklı küçük harfe döner; elle eşleme kültürden bağımsız ve deterministiktir.
    public static string Normalize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            var mapped = c switch
            {
                'İ' or 'I' or 'ı' or 'i' => 'i',
                'Ş' or 'ş' => 's',
                'Ğ' or 'ğ' => 'g',
                'Ü' or 'ü' => 'u',
                'Ö' or 'ö' => 'o',
                'Ç' or 'ç' => 'c',
                _ => char.ToLowerInvariant(c),
            };

            if (char.IsLetterOrDigit(mapped))
            {
                sb.Append(mapped);
            }
        }

        return sb.ToString();
    }
}
