using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace KoopApp.Api.Authorization;

public sealed class PermissionService(KoopAppDbContext db, IMemoryCache cache, PermissionCache permissionCache) : IPermissionService
{
    // Kısa ömür: değişiklik interceptor ile anında temizlenir; bu süre, başka bir sunucu/süreç değiştirirse sınır koyar.
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(1);

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var permissions = await cache.GetOrCreateAsync($"permissions:{userId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDuration;
            entry.AddExpirationToken(permissionCache.GetToken());
            return await LoadAsync(userId, cancellationToken);
        });
        return permissions!;
    }

    public async Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken)
        => (await GetPermissionsAsync(userId, cancellationToken)).Contains(permission);

    public void InvalidateAll() => permissionCache.Invalidate();

    private async Task<IReadOnlySet<string>> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Pasif kullanıcının izni yoktur; sorgu, kullanıcı aktif değilse boş döner.
        var values = await (
            from user in db.Users
            where user.Id == userId && user.IsActive
            join userRole in db.UserRoles on user.Id equals userRole.UserId
            join roleClaim in db.RoleClaims on userRole.RoleId equals roleClaim.RoleId
            where roleClaim.ClaimType == PermissionClaimTypes.Permission && roleClaim.ClaimValue != null
            select roleClaim.ClaimValue!)
            .Distinct()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return values.ToHashSet(StringComparer.Ordinal);
    }
}
