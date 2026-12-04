using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Infrastructure.Persistence;

/// <summary>
/// Rolleri ve varsayılan izinlerini oluşturur. İdempotenttir: her açılışta güvenle çalışır.
/// </summary>
// KARAR: Seed yalnızca VAR OLMAYAN rolü oluşturur ve varsayılan izinlerini o an verir. Var olan rolün izinlerine DOKUNMAZ.
// Neden: izinleri sonradan Admin değiştirebilir (belge, ilke 6); seed her açılışta varsayılana döndürürse bu değişiklikler kaybolur.
// Sonuçları:
//  * Kataloğa yeni izin eklendiğinde mevcut rollere OTOMATİK verilmez; ya Admin ekranından atanır ya da bilinçli bir veri migration'ı yazılır.
//  * Kataloğdan kaldırılan (eski) izinlerin rol claim'leri de otomatik silinmez; bunu temizlemek ayrı ve bilinçli bir bakım işidir
//    (kullanılmayan izin zararsızdır: hiçbir endpoint onu istemez).
public sealed class IdentitySeeder(KoopAppDbContext db, RoleManager<ApplicationRole> roleManager, ILogger<IdentitySeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var definition in Roles.All)
        {
            if (await roleManager.FindByNameAsync(definition.Name) is not null)
            {
                continue;
            }

            // Sunucu kuralı (ilke 8): Admin'e mali izin seed ile de eklenemez; ihlal varsa rol yazılmadan hata verilir.
            AdminFinancialGuard.EnsureAllowed(definition.Name, PermissionCatalog.DefaultRolePermissions[definition.Name].ToList());

            // Rol DbContext'e doğrudan eklenir (RoleManager.CreateAsync ayrı kaydeder): rol ve izinleri tek işlemde yazılır,
            // arada çökme olursa "izinsiz yarım rol" kalıp seed'in bir daha düzeltmemesi riski doğmaz.
            var role = new ApplicationRole(definition.Name, definition.DisplayName)
            {
                NormalizedName = roleManager.NormalizeKey(definition.Name),
            };
            db.Roles.Add(role);

            foreach (var permission in PermissionCatalog.DefaultRolePermissions[definition.Name])
            {
                db.RoleClaims.Add(new IdentityRoleClaim<Guid>
                {
                    RoleId = role.Id,
                    ClaimType = PermissionClaimTypes.Permission,
                    ClaimValue = permission,
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Rol oluşturuldu: {Role} ({Count} izin).", definition.Name,
                PermissionCatalog.DefaultRolePermissions[definition.Name].Count);
        }
    }
}
