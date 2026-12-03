namespace KoopApp.Api.Features.Auth;

/// <summary>JWT ayarları. SigningKey production'da ortam değişkeniyle verilir (Jwt__SigningKey).</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinimumSigningKeyLength = 32;

    public string Issuer { get; set; } = "KoopApp";
    public string Audience { get; set; } = "KoopApp";

    /// <summary>HMAC-SHA256 imza anahtarı; en az 32 karakter. Boş/kısaysa uygulama açılmaz.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 30;

    /// <summary>Bir oturum ailesinin (giriş) mutlak ömrü: rotasyonla sürekli yenilense bile bu süre sonunda yeniden giriş gerekir.</summary>
    public int RefreshFamilyMaxDays { get; set; } = 90;
}

/// <summary>Auth uç noktalarının IP başına istek sınırı (ASP.NET Core rate limiter).</summary>
public sealed class AuthRateLimitOptions
{
    public const string SectionName = "RateLimiting:Auth";

    public int PermitLimit { get; set; } = 20;
    public int WindowSeconds { get; set; } = 60;
}

/// <summary>Kimlik doğrulama sabitleri. Kural değişikliği tek yerden yapılsın diye burada toplanır.</summary>
public static class AuthPolicy
{
    public const int OtpLength = 6;
    public static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(5);
    public const int MaxOtpAttempts = 5;

    /// <summary>Aynı TC için iki OTP isteği arasındaki en kısa süre.</summary>
    public static readonly TimeSpan OtpResendCooldown = TimeSpan.FromSeconds(60);

    public const int MaxOtpRequestsPerHour = 5;
    public static readonly TimeSpan OtpHourlyWindow = TimeSpan.FromHours(1);

    /// <summary>OTP doğrulandıktan sonra şifre belirleme jetonunun ömrü.</summary>
    public static readonly TimeSpan PasswordSetupTokenLifetime = TimeSpan.FromMinutes(10);

    public const int MaxFailedPasswordAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>Şifre = tam 6 haneli rakam (PIN).</summary>
    public const int PinLength = 6;

    /// <summary>Giriş isteğinde kabul edilen en uzun şifre girdisi (yalnızca aşırı büyük girdiyi kesmek için).</summary>
    public const int MaxLoginPasswordLength = 128;

    /// <summary>
    /// Bu sayıda ardışık kilitlemeden sonra PIN geçersiz sayılır; yalnızca OTP ile sıfırlama yolu kalır.
    /// Neden: 6 haneli PIN'de güvenlik deneme sınırlarına dayanır; her 15 dk'da 5 deneme, günlere yayılırsa PIN kırılabilir.
    /// Bu kural bir saldırganın zamana yayılmış denemesini keser.
    /// </summary>
    public const int MaxConsecutiveLockouts = 3;
}
