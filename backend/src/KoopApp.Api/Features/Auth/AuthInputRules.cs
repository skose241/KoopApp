using FluentValidation;
using KoopApp.Domain.Members;

namespace KoopApp.Api.Features.Auth;

/// <summary>Auth girdileri için ortak FluentValidation kuralları. Yalnızca BİÇİM denetler; hesabın var olup olmadığını asla ele vermez.</summary>
internal static class AuthInputRules
{
    // Giriş TC'si yalnızca 11 rakam olarak denetlenir; kontrol hanesi doğrulaması burada YOK: geliştirme verisi sahte TC içerir
    // (MemberImport:ValidateNationalIdChecksum bayrağıyla aynı gerekçe) ve geçersiz TC zaten hiçbir hesapla eşleşmez.
    public static IRuleBuilderOptions<T, string> NationalIdFormat<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().WithMessage("TC kimlik no gerekli.")
            .Must(v => v is { Length: 11 } && v.All(char.IsAsciiDigit)).WithMessage("TC kimlik no 11 haneli olmalı.");

    public static IRuleBuilderOptions<T, string> PhoneFormat<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().WithMessage("Telefon numarası gerekli.")
            .Must(v => TurkishMobileNumber.TryNormalize(v, out _)).WithMessage("Geçerli bir cep telefonu numarası girin (ör. 05xx xxx xx xx).");

    // Yalnızca biçim (tam 6 rakam); kolay-PIN ve TC/telefon kuralları kullanıcı bilindiğinde (handler'da) denetlenir.
    public static IRuleBuilderOptions<T, string> NewPasswordFormat<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().WithMessage("Şifre gerekli.")
            .Must(v => v is { Length: AuthPolicy.PinLength } && v.All(char.IsAsciiDigit)).WithMessage($"Şifre tam {AuthPolicy.PinLength} haneli rakamlardan oluşmalı.");

    public static string NormalizePhone(string raw)
        => TurkishMobileNumber.TryNormalize(raw, out var e164) ? e164 : throw new InvalidOperationException("Doğrulayıcı geçerliliği denetlemişti.");
}
