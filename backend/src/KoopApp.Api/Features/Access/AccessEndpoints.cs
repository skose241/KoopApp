using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Access.ListPermissions;
using KoopApp.Api.Features.Access.ListRoles;

namespace KoopApp.Api.Features.Access;

// Not: klasör adı "Roles"/"Permissions" olmasın; aynı adlı Roles ve Permissions sınıflarını (Authorization) gölgelerdi.
public static class AccessEndpoints
{
    public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/roles", async (
                IQueryHandler<ListRolesQuery, IReadOnlyList<RoleResponse>> handler,
                CancellationToken cancellationToken) =>
                TypedResults.Ok(await handler.HandleAsync(new ListRolesQuery(), cancellationToken)))
            .WithTags("Roles")
            .WithName("ListRoles")
            .RequirePermission(Permissions.UsersRolesManage);

        app.MapGet("/api/permissions", async (
                IQueryHandler<ListPermissionsQuery, IReadOnlyList<PermissionResponse>> handler,
                CancellationToken cancellationToken) =>
                TypedResults.Ok(await handler.HandleAsync(new ListPermissionsQuery(), cancellationToken)))
            .WithTags("Permissions")
            .WithName("ListPermissions")
            .RequirePermission(Permissions.UsersRolesManage);

        return app;
    }
}
