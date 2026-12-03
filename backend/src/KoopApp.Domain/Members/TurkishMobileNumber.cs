namespace KoopApp.Domain.Members;

/// <summary>
/// Türkiye cep telefonu numarasını tek biçime (E.164: +905xxxxxxxxx) çevirir.
/// Kabul edilen girdiler: 05xx..., 5xx..., 905xx..., +905xx..., 00905xx... (boşluk, tire, nokta, parantez serbest).
/// </summary>
// Neden tek biçim: OTP/SMS bu numaraya gider ve TC + telefon eşleşmesiyle giriş yapılır; aynı numaranın farklı yazımları
// ayrı kişi gibi görünmemeli. Sabit hatlar (0212...) cep numarası olmadığı için reddedilir: SMS ulaşmaz.
public static class TurkishMobileNumber
{
    public static bool TryNormalize(string? raw, out string e164)
    {
        e164 = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var digits = new System.Text.StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c is >= '0' and <= '9')
            {
                digits.Append(c);
            }
            else if (c == '+' && i == 0)
            {
                // Başta tek '+' serbest; rakamlara eklenmez, "90" öneki zaten aşağıda ele alınır.
            }
            else if (c is ' ' or '-' or '.' or '(' or ')' or ' ')
            {
                // biçimlendirme karakteri
            }
            else
            {
                return false;
            }
        }

        var s = digits.ToString();
        if (s.StartsWith("00", StringComparison.Ordinal))
        {
            s = s[2..];
        }

        // Ulusal 10 haneli forma (5xxxxxxxxx) indirge.
        if (s.Length == 12 && s.StartsWith("90", StringComparison.Ordinal))
        {
            s = s[2..];
        }
        else if (s.Length == 11 && s[0] == '0')
        {
            s = s[1..];
        }

        // Cep numaraları 5 ile başlar ve 10 hanedir (operatör kodu 50x-55x, 59x vb.).
        if (s.Length != 10 || s[0] != '5')
        {
            return false;
        }

        e164 = "+90" + s;
        return true;
    }
}
