using KoopApp.Api.Authorization;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Infrastructure.Persistence;

/// <summary>
/// Açılışta (migration + seed'den sonra) veritabanındaki rol izinlerinin değişmezlerini doğrular:
/// Admin niteliğindeki hiçbir rol mali izin taşımamalı (belge, ilke 8). Seed ve migration bunu ihlal ederse uygulama AÇILMAZ.
/// </summary>
// Neden açılışta: izinleri değiştiren her yol (seed, elle yazılmış veri migration'ı, ileride rol düzenleme ucu) aynı kapıdan geçsin;
// kural kodda tek yerde (AdminFinancialGuard) durur, burası yalnızca "veritabanındaki gerçek durumu" ona sorar.
public static class RoleInvariantVerifier
{
    public static async Task VerifyAsync(KoopAppDbContext db, CancellationToken cancellationToken = default)
    {
        var roles = await db.Roles.AsNoTracking().Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken);
        var claims = await db.RoleClaims.AsNoTracking()
            .Where(c => c.ClaimType == PermissionClaimTypes.Permission && c.ClaimValue != null)
            .Select(c => new { c.RoleId, Permission = c.ClaimValue! })
            .ToListAsync(cancellationToken);
        var byRole = claims.ToLookup(c => c.RoleId, c => c.Permission);

        foreach (var role in roles)
        {
            AdminFinancialGuard.EnsureAllowed(role.Name ?? string.Empty, byRole[role.Id].ToList());
        }
    }
}
