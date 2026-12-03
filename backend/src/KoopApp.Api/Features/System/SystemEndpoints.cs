using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.System.GetSystemStatus;

namespace KoopApp.Api.Features.System;

public static class SystemEndpoints
{
    // Her özellik kendi endpoint'lerini burada eşler; Program.cs yalnızca bu metodu çağırır.
    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/system").WithTags("System");

        group.MapGet("/status", async (
                IQueryHandler<GetSystemStatusQuery, SystemStatusResponse> handler,
                CancellationToken cancellationToken) =>
                TypedResults.Ok(await handler.HandleAsync(new GetSystemStatusQuery(), cancellationToken)))
            // WithName = OpenAPI operationId; Orval bu isimle istemci fonksiyonu üretir.
            .WithName("GetSystemStatus");

        return app;
    }
}
