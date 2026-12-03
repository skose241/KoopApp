using KoopApp.Api.Infrastructure.Auditing;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;

namespace KoopApp.Api.Identity;

/// <summary>
/// Sistemdeki kişi (çiftçi, çalışan, muhasebeci...). Rol bilgisi kullanıcıda değil, Identity'nin kullanıcı-rol tablosundadır;
/// bir kişi birden fazla role sahip olabilir.
/// </summary>
// TC no BURADA tutulur (üye olmayan personel de TC ile giriş yapar); üyeye özgü bilgiler Member varlığındadır (Features/Members).
public class ApplicationUser : IdentityUser<Guid>, IAuditable
{
    public ApplicationUser()
    {
        // Sıralı (v7) Guid: indeks yerelliği iyidir; kimlik kayıt anında, veritabanına gitmeden bellidir (audit buna ihtiyaç duyar).
        Id = Guid.CreateVersion7();

        // Identity'de varsayılan false: kilitleme KAPALI kalır ve 5 yanlış şifre kuralı sessizce işlemez. Her hesapta açık olmalı.
        LockoutEnabled = true;
    }

    /// <summary>
    /// TC kimlik no, Data Protection ile şifreli. Giriş tanımlayıcısıdır; tek doğruluk kaynağı burasıdır (Member'da tutulmaz).
    /// Null olabilir: TC'siz hesaplar (ör. teknik/test hesapları) TC ile giriş yapamaz. Audit'e ASLA yazılmaz (KVKK).
    /// </summary>
    [AuditIgnore]
    public string? NationalIdEncrypted { get; set; }

    /// <summary>TC'nin HMAC-SHA256 arama hash'i; benzersiz indeks (null'lar çakışmaz). Audit'e yazılmaz.</summary>
    [AuditIgnore]
    public string? NationalIdHash { get; set; }

    [AuditMasked]
    public string FullName { get; set; } = string.Empty;

    /// <summary>Pasif kullanıcı giriş yapamaz ve hiçbir izne sahip sayılmaz.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Hesap aktivasyon durumu. IsActive'den AYRI bir kavramdır:
    /// IsActive = kooperatifin hesabı pasifleştirmesi (giriş ve izin kapanır); AccountStatus = kişinin hesabını ilk kez
    /// (tek seferlik OTP ile) kurup kurmadığı. Pasifleştirilmiş bir hesap Active olabilir; aktivasyon bekleyen hesap IsActive olabilir.
    /// </summary>
    // Varsayılan "bekliyor": parolası olmayan hesap yanlışlıkla "aktif" görünmesin (güvenli taraf).
    public AccountStatus AccountStatus { get; set; } = AccountStatus.PendingActivation;

    /// <summary>Başarılı girişten beri art arda kaç kez kilitlendi. Başarılı girişte/PIN belirlemede sıfırlanır.</summary>
    public int ConsecutiveLockoutCount { get; set; }

    /// <summary>
    /// Telefon değişikliği sonrası bekleme (belge, ilke 10): bu andan ÖNCE yeni telefonla "PIN'imi unuttum" kodu gönderilmez.
    /// Null = engel yok. Yalnızca aktive edilmiş hesaplarda dolar; mevcut PIN çalışmaya devam eder.
    /// </summary>
    public DateTime? PasswordResetBlockedUntilUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = TimeProvider.System.GetUtcNow().UtcDateTime;

    // Salt okunur: EF bunu sütun yapmaz.
    public AuditCategory AuditCategory => AuditCategory.Technical;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccountStatus
{
    /// <summary>Excel'den içe aktarıldı; kullanıcı henüz OTP ile giriş yapıp parolasını belirlemedi (parolası yok).</summary>
    PendingActivation = 0,

    /// <summary>Kullanıcı hesabını kurdu (parolasını belirledi).</summary>
    Active = 1,

    /// <summary>
    /// Ardışık kilitlemeler nedeniyle PIN geçersiz kılındı (bkz. AuthPolicy.MaxConsecutiveLockouts). Giriş yapılamaz;
    /// yalnızca "şifremi unuttum" (OTP) akışıyla yeni PIN belirlenince tekrar Active olur.
    /// </summary>
    PasswordResetRequired = 2,
}
