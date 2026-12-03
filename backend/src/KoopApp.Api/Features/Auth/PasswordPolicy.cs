using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;

namespace KoopApp.Api.Features.Auth;

/// <summary>
/// Şifre (PIN) kuralları: tam 6 hane, yalnızca rakam. Saf mantık; veritabanı gerektirmez, birim testle sınanır.
/// </summary>
// KARAR (kullanıcı kararı): şifre herkes için 6 haneli rakamdır (PIN). Neden: köydeki kullanıcıların (çoğu yaşlı) hatırlayıp
// girebileceği biçim bu. Bedeli: 6 haneli PIN'in olasılık uzayı küçüktür (1 milyon); güvenlik PAROLA KARMAŞIKLIĞINA DEĞİL
// DENEME SINIRLARINA dayanır: 5 yanlışta 15 dk kilit, 3 ardışık kilitten sonra PIN geçersiz (OTP ile sıfırlama şart), IP başına
// hız sınırı. Ayrıca tahmin edilmesi en kolay PIN'ler (aynı hane, ardışık, tekrar, doğum yılı, TC/telefon parçası) reddedilir.
public static class PasswordPolicy
{
    /// <param name="nationalId">Kullanıcının TC'si (varsa); içindeki herhangi 6 ardışık hane PIN olamaz.</param>
    /// <param name="phoneNumber">Kullanıcının telefonu (varsa); aynı kural.</param>
    /// <returns>Türkçe hata mesajları; boşsa PIN kabul edilir.</returns>
    public static IReadOnlyList<string> Validate(string? password, string? nationalId, string? phoneNumber)
    {
        var errors = new List<string>();
        if (password is null || password.Length != AuthPolicy.PinLength || !password.All(char.IsAsciiDigit))
        {
            errors.Add($"Şifre tam {AuthPolicy.PinLength} haneli rakamlardan oluşmalı.");
            return errors; // biçim yanlışken diğer ipuçlarını vermeye gerek yok
        }

        if (IsSingleRepeatedDigit(password) || IsSequence(password) || IsRepeatedPattern(password) || LooksLikeBirthYear(password))
        {
            errors.Add("Bu şifre çok kolay tahmin edilebilir (ör. 111111, 123456, 121212, doğum yılı). Lütfen farklı bir şifre seçin.");
        }

        if (ContainsWindow(nationalId, password))
        {
            errors.Add("Şifre TC kimlik numaranızın bir parçası olamaz.");
        }

        if (ContainsWindow(phoneNumber, password))
        {
            errors.Add("Şifre telefon numaranızın bir parçası olamaz.");
        }

        return errors;
    }

    // Rakam dizisinde (TC / telefon) pin ile aynı olan 6 ardışık hane var mı? Telefondaki +90/0 gibi öneklerin etkisi yok: yalnızca rakamlara bakılır.
    private static bool ContainsWindow(string? source, string pin)
        => source is { Length: > 0 } && new string(source.Where(char.IsAsciiDigit).ToArray()).Contains(pin, StringComparison.Ordinal);

    private static bool IsSingleRepeatedDigit(string pin) => pin.All(c => c == pin[0]);

    // 123456, 234567, 654321, 012345, 543210
    private static bool IsSequence(string pin)
    {
        var step = pin[1] - pin[0];
        return step is 1 or -1 && Enumerable.Range(1, pin.Length - 1).All(i => pin[i] - pin[i - 1] == step);
    }

    // 121212, 123123, 112233, 454545
    private static bool IsRepeatedPattern(string pin)
        => pin[..2] == pin[2..4] && pin[..2] == pin[4..]              // abababab -> abab ab
           || pin[..3] == pin[3..]                                      // abcabc
           || (pin[0] == pin[1] && pin[2] == pin[3] && pin[4] == pin[5]); // aabbcc

    // İlk 4 hane 1900-2099: doğum yılı biçimi (ör. 198503).
    private static bool LooksLikeBirthYear(string pin) => int.Parse(pin[..4], global::System.Globalization.CultureInfo.InvariantCulture) is >= 1900 and <= 2099;
}

/// <summary>Identity'nin şifre doğrulama hattına <see cref="PasswordPolicy"/>'yi bağlar.</summary>
public sealed class PasswordPolicyValidator(INationalIdProtector protector) : IPasswordValidator<ApplicationUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        var nationalId = user.NationalIdEncrypted is null ? null : protector.Decrypt(user.NationalIdEncrypted);
        var errors = PasswordPolicy.Validate(password, nationalId, user.PhoneNumber);
        return Task.FromResult(errors.Count == 0
            ? IdentityResult.Success
            : IdentityResult.Failed(errors.Select(e => new IdentityError { Code = "PasswordPolicy", Description = e }).ToArray()));
    }
}
