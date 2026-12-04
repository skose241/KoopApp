using System.Security.Cryptography;
using KoopApp.Api.Infrastructure.Security;

namespace KoopApp.Api.Features.Auth;

public enum OtpPurpose
{
    /// <summary>İlk giriş: hesap PendingActivation.</summary>
    Activation = 0,

    /// <summary>Şifremi unuttum: hesap Active.</summary>
    PasswordReset = 1,

    /// <summary>
    /// Telefon değişikliği (belge, ilke 10): kod YENİ telefona gider, kodu personel girer. Giriş akışının (ilk giriş / PIN sıfırlama)
    /// ucundan ASLA başlatılamaz; yalnızca yetkili personelin telefon değiştirme ucu bu amaçla satır açar.
    /// </summary>
    PhoneChange = 2,
}

public enum OtpVerificationOutcome
{
    Verified,
    WrongCode,
    Expired,
    AttemptsExhausted,
    AlreadyUsed,

    /// <summary>İstek hiçbir kullanıcıyla eşleşmemişti (SMS gönderilmedi).</summary>
    NoUser,
}

/// <summary>
/// Bir OTP isteği ve onun yaşam döngüsü: kod -> doğrulama -> şifre belirleme jetonu -> şifre belirlendi.
/// </summary>
// KARAR: Eşleşmeyen (TC/telefon tutmayan) istekler de satır olarak yazılır (UserId = null, SMS gitmez). Neden: hız sınırları
// ("TC başına/telefon başına saatte 5") eşleşen ve eşleşmeyen isteklerde AYNI davranmalı; yoksa 429 yanıtı hesabın var olduğunu
// ele verirdi (kullanıcı numaralandırma). Satırda ham TC/telefon yok, yalnızca anahtarlı özetler var.
public class OtpChallenge
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public OtpPurpose Purpose { get; init; }

    public string NationalIdHash { get; init; } = string.Empty;

    public string PhoneHash { get; init; } = string.Empty;

    /// <summary>Eşleşen kullanıcı; null = eşleşme yok (SMS gönderilmedi).</summary>
    public Guid? UserId { get; init; }

    /// <summary>OTP'nin HMAC özeti (kodun kendisi saklanmaz).</summary>
    public string CodeHash { get; init; } = string.Empty;

    public DateTime CreatedAtUtc { get; init; }

    public DateTime ExpiresAtUtc { get; init; }

    public int FailedAttempts { get; set; }

    /// <summary>OTP doğrulandı ya da (deneme hakkı bitince) geçersiz kılındı. Dolu ise kod bir daha kullanılamaz.</summary>
    public DateTime? ConsumedAtUtc { get; set; }

    public string? SetupTokenHash { get; set; }

    public DateTime? SetupTokenExpiresAtUtc { get; set; }

    public DateTime? SetupTokenUsedAtUtc { get; set; }

    // Eşzamanlı güncellemelerde iyimser eşzamanlılık denetimi (PostgreSQL xmin): şifre belirleme tracked güncellemeyle çakışırsa yakalanır.
    public uint Version { get; set; }

    public static string GenerateCode()
        // Kriptografik rastgele; Random kullanılmaz. Başta sıfır olabilir ("004213").
        => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", global::System.Globalization.CultureInfo.InvariantCulture);

    public static string HashCode(IKeyedHasher hasher, Guid challengeId, string code)
        // Kod, satırın kimliğiyle birlikte özetlenir: bir satırın özeti başka satıra taşınamaz.
        => hasher.Compute("otp", challengeId.ToString("N") + ":" + code);

    /// <summary>
    /// Kodu SAF olarak değerlendirir (durumu DEĞİŞTİRMEZ). Deneme sayacı ve "tüketildi" işareti veritabanında ATOMİK güncellenir
    /// (VerifyOtp handler'ı); bellekte oku-artır-yaz yapılırsa paralel yanlış denemeler sayaçta kaybolur.
    /// </summary>
    public OtpVerificationOutcome Check(string code, DateTime nowUtc, IKeyedHasher hasher)
    {
        if (UserId is null)
        {
            return OtpVerificationOutcome.NoUser;
        }

        if (ConsumedAtUtc is not null)
        {
            return FailedAttempts >= AuthPolicy.MaxOtpAttempts ? OtpVerificationOutcome.AttemptsExhausted : OtpVerificationOutcome.AlreadyUsed;
        }

        if (nowUtc >= ExpiresAtUtc)
        {
            return OtpVerificationOutcome.Expired;
        }

        return hasher.Equals("otp", Id.ToString("N") + ":" + code, CodeHash) ? OtpVerificationOutcome.Verified : OtpVerificationOutcome.WrongCode;
    }

    public bool IsSetupTokenUsable(DateTime nowUtc)
        => SetupTokenHash is not null && SetupTokenUsedAtUtc is null && SetupTokenExpiresAtUtc is { } expires && nowUtc < expires;
}
