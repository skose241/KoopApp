using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Me.GetMyPermissions;

namespace KoopApp.Api.Features.Me;

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me").WithTags("Me");

        // Yalnızca kimliğin doğrulanmış olması yeter: kendi izinlerini herkes görebilir (web menüleri buna göre çizilir).
        group.MapGet("/permissions", async (
                IQueryHandler<GetMyPermissionsQuery, MyPermissionsResponse> handler,
                CancellationToken cancellationToken) =>
                TypedResults.Ok(await handler.HandleAsync(new GetMyPermissionsQuery(), cancellationToken)))
            .WithName("GetMyPermissions")
            .RequireAuthorization()
            .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }
}
