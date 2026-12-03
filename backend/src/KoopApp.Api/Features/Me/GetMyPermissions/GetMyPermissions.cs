using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;

namespace KoopApp.Api.Features.Me.GetMyPermissions;

public sealed record GetMyPermissionsQuery;

public sealed record MyPermissionsResponse(Guid UserId, IReadOnlyList<string> Permissions);

public sealed class GetMyPermissionsHandler(ICurrentUser currentUser, IPermissionService permissionService)
    : IQueryHandler<GetMyPermissionsQuery, MyPermissionsResponse>
{
    public async Task<MyPermissionsResponse> HandleAsync(GetMyPermissionsQuery query, CancellationToken cancellationToken)
    {
        // Endpoint RequireAuthorization ile korunur; buraya kimliksiz gelinmez. Gelirse bu bir programlama hatasıdır.
        var userId = currentUser.UserId ?? throw new InvalidOperationException("Kimliği doğrulanmış kullanıcı bekleniyordu.");
        var permissions = await permissionService.GetPermissionsAsync(userId, cancellationToken);
        return new MyPermissionsResponse(userId, permissions.Order(StringComparer.Ordinal).ToList());
    }
}
