using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.AspNetCore.Identity;

namespace KoopApp.Api.Identity;

/// <summary>Bir izin paketi. İzinler rolün "permission" claim'leri olarak saklanır.</summary>
public class ApplicationRole : IdentityRole<Guid>, IAuditable
{
    public ApplicationRole()
    {
        Id = Guid.CreateVersion7();
    }

    public ApplicationRole(string name, string displayName) : this()
    {
        Name = name;
        DisplayName = displayName;
    }

    /// <summary>Arayüzde gösterilen Türkçe ad (ör. "Yönetim Kurulu"). Name ise kararlı, İngilizce teknik addır.</summary>
    public string DisplayName { get; set; } = string.Empty;

    public AuditCategory AuditCategory => AuditCategory.Technical;
}
