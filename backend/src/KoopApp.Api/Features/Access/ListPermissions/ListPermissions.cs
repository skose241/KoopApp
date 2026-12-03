using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;

namespace KoopApp.Api.Features.Access.ListPermissions;

public sealed record ListPermissionsQuery;

public sealed record PermissionResponse(string Name, string Description, string Group, bool IsFinancial);

// Katalog bellekte olduğu için veritabanına gidilmez; yine de endpoint'ler tek tip (handler) olsun diye aynı kalıpla yazılır.
public sealed class ListPermissionsHandler : IQueryHandler<ListPermissionsQuery, IReadOnlyList<PermissionResponse>>
{
    public Task<IReadOnlyList<PermissionResponse>> HandleAsync(ListPermissionsQuery query, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<PermissionResponse>>(PermissionCatalog.All
            .Select(p => new PermissionResponse(p.Name, p.Description, p.Group, p.IsFinancial))
            .ToList());
}
