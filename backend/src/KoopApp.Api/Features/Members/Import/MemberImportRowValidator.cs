using System.Globalization;
using System.Text.RegularExpressions;
using KoopApp.Domain.Members;

namespace KoopApp.Api.Features.Members.Import;

internal sealed record RowValidation(ParsedMemberRow? Row, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, string? Code);

/// <summary>
/// Tek satırın biçim kontrolleri (veritabanına bakmaz). Mesajlar Türkçedir ve KİŞİSEL VERİ İÇERMEZ:
/// TC yalnızca maskeli, telefon ve ad hiç yazılmaz (rapor ve log güvenli kalsın).
/// </summary>
internal static partial class MemberImportRowValidator
{
    // Üye kodu: 2-6 harf, tire, 1-6 rakam (ör. CFT-001). Büyük harfe normalize edilir.
    [GeneratedRegex(@"^[A-Z]{2,6}-\d{1,6}$")]
    private static partial Regex CodePattern();

    // Devir borcu metin ise: yalnızca rakam ve en fazla bir ondalık ayırıcı (',' ya da '.'); binlik ayırıcı KABUL EDİLMEZ.
    // Neden: "1.234" Türkçe'de bin iki yüz otuz dört, İngilizce'de bir virgül iki üç dört; tahmin edip yanlış tutar yazmaktansa hata veririz.
    [GeneratedRegex(@"^\d+([.,]\d+)?$")]
    private static partial Regex AmountPattern();

    public const decimal MaxAmount = 9_999_999_999m;

    public static RowValidation Validate(RawMemberRow raw, bool validateChecksum)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        // --- Üye kodu ---
        var code = raw.Code.Trim().ToUpperInvariant();
        string? validCode = null;
        if (code.Length == 0)
        {
            errors.Add("Üye kodu boş.");
        }
        else if (!CodePattern().IsMatch(code))
        {
            errors.Add("Üye kodu biçimi geçersiz (beklenen örnek: CFT-001).");
        }
        else
        {
            validCode = code;
        }

        // --- TC ---
        var nationalId = raw.NationalId.Trim();
        string? validNationalId = null;
        if (nationalId.Length == 0)
        {
            errors.Add("TC kimlik no boş.");
        }
        else
        {
            switch (NationalIdValidator.Check(nationalId))
            {
                case NationalIdCheck.Valid:
                    validNationalId = nationalId;
                    break;
                case NationalIdCheck.InvalidLength:
                    errors.Add("TC kimlik no 11 haneli olmalı.");
                    break;
                case NationalIdCheck.NonDigit:
                    errors.Add("TC kimlik no yalnızca rakamlardan oluşmalı.");
                    break;
                case NationalIdCheck.LeadingZero:
                    errors.Add("TC kimlik no 0 ile başlayamaz.");
                    break;
                case NationalIdCheck.InvalidChecksum:
                    var message = $"TC kimlik no kontrol hanesi doğrulanamadı ({NationalIdValidator.Mask(nationalId)}).";
                    if (validateChecksum)
                    {
                        errors.Add(message);
                    }
                    else
                    {
                        // Yalnızca geliştirme: örnek veri sahte TC içerir, satır yine alınır.
                        warnings.Add(message);
                        validNationalId = nationalId;
                    }

                    break;
            }
        }

        // --- Ad soyad ---
        var fullName = raw.FullName.Trim();
        string? validName = null;
        if (fullName.Length == 0)
        {
            errors.Add("Ad soyad boş.");
        }
        else if (fullName.Length > 200)
        {
            errors.Add("Ad soyad en fazla 200 karakter olabilir.");
        }
        else
        {
            validName = fullName;
        }

        // --- Telefon ---
        string? validPhone = null;
        if (string.IsNullOrWhiteSpace(raw.Phone))
        {
            errors.Add("Cep telefonu boş.");
        }
        else if (TurkishMobileNumber.TryNormalize(raw.Phone, out var e164))
        {
            validPhone = e164;
        }
        else
        {
            errors.Add("Cep telefonu geçersiz (Türkiye cep numarası bekleniyor, ör. 05xx xxx xx xx).");
        }

        // --- Mahalle (isteğe bağlı) ---
        var neighborhood = raw.Neighborhood.Trim();
        var neighborhoodOk = neighborhood.Length <= 200;
        if (!neighborhoodOk)
        {
            errors.Add("Mahalle / mevki en fazla 200 karakter olabilir.");
        }

        // --- Devir borcu (boş = 0) ---
        decimal? balance = ParseBalance(raw.Balance, errors);

        if (errors.Count > 0 || validCode is null || validNationalId is null || validName is null || validPhone is null || balance is null)
        {
            return new RowValidation(null, errors, warnings, validCode);
        }

        return new RowValidation(
            new ParsedMemberRow(raw.RowNumber, validCode, validNationalId, validName, validPhone, neighborhood, balance.Value),
            errors, warnings, validCode);
    }

    private static decimal? ParseBalance(string text, List<string> errors)
    {
        text = text.Replace("₺", string.Empty).Replace("TL", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        if (text.Length == 0)
        {
            return 0m; // boş = 0
        }

        if (text.StartsWith('-'))
        {
            errors.Add("Devir borcu negatif olamaz.");
            return null;
        }

        if (!AmountPattern().IsMatch(text) ||
            !decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            errors.Add("Devir borcu sayı olmalı (binlik ayırıcı kullanmayın, ondalık için virgül ya da nokta).");
            return null;
        }

        if (decimal.Round(value, 2) != value)
        {
            errors.Add("Devir borcu en fazla 2 ondalık basamak içerebilir.");
            return null;
        }

        if (value > MaxAmount)
        {
            errors.Add("Devir borcu çok büyük.");
            return null;
        }

        return value;
    }
}
