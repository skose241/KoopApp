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

/// <summary>
/// Telefon değişikliği ayarları (belge, ilke 10). Kooperatif/işletme değiştirebilsin diye kodda sabit değil ayardır
/// (Auth:PhoneChange). Varsayılan 72 saattir.
/// </summary>
public sealed class PhoneChangeOptions
{
    public const string SectionName = "Auth:PhoneChange";

    /// <summary>
    /// Aktif hesabın telefonu değiştikten sonra bu kadar saat boyunca YENİ telefonla "PIN'imi unuttum" kodu gönderilmez
    /// (mevcut PIN çalışmaya devam eder). Neden: değişikliği yapan personel numarayı kendi telefonuyla değiştirmişse SMS kodu ona gider;
    /// bekleme, gerçek sahibine durumu fark edip itiraz etme zamanı tanır.
    /// </summary>
    public int PasswordResetHoldHours { get; set; } = 72;

    public TimeSpan PasswordResetHold => TimeSpan.FromHours(Math.Max(0, PasswordResetHoldHours));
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

    /// <summary>(TC, IP) çifti başına ardışık yanlış PIN sınırı; dolunca YALNIZCA o çift için <see cref="LockoutDuration"/> kilit.</summary>
    public const int MaxFailedPasswordAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>
    /// TC başına, IP'den BAĞIMSIZ geniş sınır: <see cref="NationalIdFailureWindow"/> içinde bu kadar yanlış PIN (tüm IP'ler toplam)
    /// dolarsa TC <see cref="NationalIdLockoutDuration"/> boyunca kilitlenir ve bu bir "ardışık kilit" sayılır.
    /// Neden 30/saat: tek IP (çift kilidiyle) saatte en fazla ~20-25 yanlış sayabilir, yani tek başına bu sınırı tetikleyemez;
    /// gerçek kullanıcı kendi yanlışlarıyla (çift kilidi zaten 5'te durdurur) ulaşamaz. Farklı IP'lerden saldırı ise saatte en çok 30
    /// tahminle (günde 720; 1.000.000 olasılıklı PIN'e karşı) sınırlanır ve 3 ardışık kilitte PIN geçersiz olur.
    /// </summary>
    public const int MaxFailedPasswordAttemptsPerNationalId = 30;
    public static readonly TimeSpan NationalIdFailureWindow = TimeSpan.FromHours(1);
    public static readonly TimeSpan NationalIdLockoutDuration = TimeSpan.FromHours(1);

    /// <summary>Şifre = tam 6 haneli rakam (PIN).</summary>
    public const int PinLength = 6;

    /// <summary>Giriş isteğinde kabul edilen en uzun şifre girdisi (yalnızca aşırı büyük girdiyi kesmek için).</summary>
    public const int MaxLoginPasswordLength = 128;

    /// <summary>
    /// TC başına geniş sınırın (<see cref="MaxFailedPasswordAttemptsPerNationalId"/>) art arda bu sayıda dolmasından sonra
    /// (arada başarılı giriş olmadan) PIN geçersiz sayılır; yalnızca OTP ile sıfırlama yolu kalır.
    /// Neden: 6 haneli PIN'de güvenlik deneme sınırlarına dayanır. Sayım TC başına olduğu için tek bir IP bu kuralı tetikleyemez
    /// (kurbanın PIN'ini geçersiz kılma saldırısı kapanır); çok IP'den dağıtık tahmin ise en çok 3 x 30 denemede durur.
    /// </summary>
    public const int MaxConsecutiveLockouts = 3;
}
