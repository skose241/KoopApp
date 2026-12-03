using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.AspNetCore.Identity;

namespace KoopApp.Api.Identity;

/// <summary>
/// Sistemdeki kişi (çiftçi, çalışan, muhasebeci...). Rol bilgisi kullanıcıda değil, Identity'nin kullanıcı-rol tablosundadır;
/// bir kişi birden fazla role sahip olabilir.
/// </summary>
// YER BIRAKILDI: TC no (şifreli + arama için hash), üye no vb. alanlar üye Excel'i/içe aktarma işiyle gelecek.
// O alanlar eklendiğinde audit'e yazılmamaları için [AuditIgnore] ile işaretlenmelidir (KVKK).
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

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Salt okunur: EF bunu sütun yapmaz.
    public AuditCategory AuditCategory => AuditCategory.Technical;
}
