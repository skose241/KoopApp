namespace KoopApp.Api.Features.Auth;

/// <summary>Başarılı giriş/yenileme yanıtı. Tokenlar yanıt gövdesindedir (mobil için cookie değil).</summary>
public sealed record AuthSessionResponse(
    string TokenType,
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    AuthUserInfo User);

public sealed record AuthUserInfo(Guid Id, string FullName);

/// <summary>OTP doğrulandıktan sonra dönen tek kullanımlık şifre belirleme jetonu.</summary>
public sealed record PasswordSetupTokenResponse(string PasswordSetupToken, DateTime ExpiresAtUtc);

public enum AuthFailure
{
    None = 0,

    /// <summary>TC/şifre hatalı, hesap pasif/aktive edilmemiş ya da token geçersiz. Nedeni ayırt EDİLMEZ (numaralandırma).</summary>
    InvalidCredentials,

    /// <summary>Hesap kilitli (çok fazla hatalı şifre).</summary>
    LockedOut,

    /// <summary>3 ardışık kilitlemeden sonra PIN geçersiz; yalnızca "şifremi unuttum" (OTP) ile yeni PIN belirlenebilir.</summary>
    PinResetRequired,

    /// <summary>OTP/jeton geçersiz, süresi dolmuş ya da deneme hakkı bitmiş.</summary>
    InvalidCode,

    /// <summary>Şifre kurallara uymuyor (Errors dolu).</summary>
    PasswordRejected,

    /// <summary>Hız sınırı (RetryAfter dolu).</summary>
    RateLimited,
}

/// <summary>
/// İş kuralı sonucu. Neden istisna değil: yanlış şifre/yeniden kullanılan token gibi durumlarda yapılan değişiklikler
/// (sayaç artışı, aile iptali, audit) KAYDEDİLMELİ; istisna fırlatmak akışı kesip bunları kaybettirirdi.
/// </summary>
public sealed record AuthResult<T>(T? Value, AuthFailure Failure = AuthFailure.None, IReadOnlyList<string>? Errors = null, TimeSpan? RetryAfter = null)
{
    public bool Succeeded => Failure == AuthFailure.None;

    public static AuthResult<T> Ok(T value) => new(value);

    public static AuthResult<T> Fail(AuthFailure failure, IReadOnlyList<string>? errors = null, TimeSpan? retryAfter = null)
        => new(default, failure, errors, retryAfter);
}
