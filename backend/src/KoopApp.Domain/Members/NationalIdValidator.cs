namespace KoopApp.Domain.Members;

public enum NationalIdCheck
{
    Valid = 0,

    /// <summary>11 hane değil.</summary>
    InvalidLength = 1,

    /// <summary>Rakam dışı karakter içeriyor.</summary>
    NonDigit = 2,

    /// <summary>İlk hane 0 olamaz.</summary>
    LeadingZero = 3,

    /// <summary>10. ve/veya 11. kontrol hanesi algoritmaya uymuyor.</summary>
    InvalidChecksum = 4,
}

/// <summary>
/// T.C. kimlik numarası biçim ve kontrol hanesi doğrulaması. Saf fonksiyon: altyapı bağımlılığı yok, hiçbir şey loglamaz/saklamaz.
/// </summary>
// Neden ayrı sonuçlar: içe aktarmada "11 hane/rakam" hataları her zaman hatadır, ama "kontrol hanesi" hatası geliştirme
// ortamında (örnek veri sahte TC içerir) bayrakla uyarıya çevrilebilir; çağıran bu ayrımı yapabilsin.
public static class NationalIdValidator
{
    public static NationalIdCheck Check(string? value)
    {
        if (value is null || value.Length != 11)
        {
            return NationalIdCheck.InvalidLength;
        }

        foreach (var c in value)
        {
            if (c is < '0' or > '9')
            {
                return NationalIdCheck.NonDigit;
            }
        }

        if (value[0] == '0')
        {
            return NationalIdCheck.LeadingZero;
        }

        Span<int> d = stackalloc int[11];
        for (var i = 0; i < 11; i++)
        {
            d[i] = value[i] - '0';
        }

        // 10. hane = ((1,3,5,7,9. hanelerin toplamı * 7) - (2,4,6,8. hanelerin toplamı)) mod 10
        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        var tenth = (((odd * 7) - even) % 10 + 10) % 10; // C#'ta % negatif sonuç verebilir; 0..9'a çekilir

        // 11. hane = ilk 10 hanenin toplamı mod 10
        var eleventh = (odd + even + d[9]) % 10;

        return d[9] == tenth && d[10] == eleventh ? NationalIdCheck.Valid : NationalIdCheck.InvalidChecksum;
    }

    /// <summary>"10456789012" -> "104******12". Log, hata mesajı ve API yanıtında açık TC yerine yalnızca bu kullanılır.</summary>
    public static string Mask(string nationalId)
        => nationalId.Length == 11 ? string.Concat(nationalId.AsSpan(0, 3), "******", nationalId.AsSpan(9, 2)) : "***";

    public static bool IsValid(string? value) => Check(value) == NationalIdCheck.Valid;
}
