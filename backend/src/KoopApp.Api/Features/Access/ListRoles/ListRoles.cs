using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Access.ListRoles;

public sealed record ListRolesQuery;

/// <param name="IsFinancial">Mali rol mu (izin içeriğinden): atanması öneri + Yönetim Kurulu onayı gerektirir.</param>
/// <param name="IsAdmin">Kullanıcı/rol yönetimi iznini taşıyor mu (mali bir rolle aynı kişide birleşemez).</param>
public sealed record RoleResponse(Guid Id, string Name, string DisplayName, bool IsFinancial, bool IsAdmin, IReadOnlyList<string> Permissions);

public sealed class ListRolesHandler(KoopAppDbContext db) : IQueryHandler<ListRolesQuery, IReadOnlyList<RoleResponse>>
{
    public async Task<IReadOnlyList<RoleResponse>> HandleAsync(ListRolesQuery query, CancellationToken cancellationToken)
    {
        var roles = await db.Roles.AsNoTracking().OrderBy(r => r.DisplayName).ToListAsync(cancellationToken);

        var claims = await db.RoleClaims.AsNoTracking()
            .Where(c => c.ClaimType == PermissionClaimTypes.Permission && c.ClaimValue != null)
            .Select(c => new { c.RoleId, Permission = c.ClaimValue! })
            .ToListAsync(cancellationToken);

        var byRole = claims.ToLookup(c => c.RoleId, c => c.Permission);

        return roles
            .Select(r =>
            {
                var permissions = byRole[r.Id].Order(StringComparer.Ordinal).ToList();
                var kind = RoleClassification.Classify(permissions);
                return new RoleResponse(r.Id, r.Name ?? string.Empty, r.DisplayName, kind.IsFinancial, kind.IsAdmin, permissions);
            })
            .ToList();
    }
}
