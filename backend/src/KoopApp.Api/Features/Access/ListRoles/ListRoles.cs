using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Access.ListRoles;

public sealed record ListRolesQuery;

public sealed record RoleResponse(Guid Id, string Name, string DisplayName, IReadOnlyList<string> Permissions);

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
            .Select(r => new RoleResponse(r.Id, r.Name ?? string.Empty, r.DisplayName, byRole[r.Id].Order(StringComparer.Ordinal).ToList()))
            .ToList();
    }
}
