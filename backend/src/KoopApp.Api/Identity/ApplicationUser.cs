using KoopApp.Api.Infrastructure.Auditing;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;

namespace KoopApp.Api.Identity;

/// <summary>
/// Sistemdeki kişi (çiftçi, çalışan, muhasebeci...). Rol bilgisi kullanıcıda değil, Identity'nin kullanıcı-rol tablosundadır;
/// bir kişi birden fazla role sahip olabilir.
/// </summary>
// TC no ve üye bilgileri burada DEĞİL, Member varlığındadır (Features/Members): kullanıcı hesabı çalışan/admin için de vardır.
public class ApplicationUser : IdentityUser<Guid>, IAuditable
{
    public ApplicationUser()
    {
        // Sıralı (v7) Guid: indeks yerelliği iyidir; kimlik kayıt anında, veritabanına gitmeden bellidir (audit buna ihtiyaç duyar).
        Id = Guid.CreateVersion7();
    }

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

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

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
}
