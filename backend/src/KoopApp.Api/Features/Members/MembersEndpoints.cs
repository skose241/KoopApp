using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Members.GetMember;
using KoopApp.Api.Features.Members.GetMyMember;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Features.Members.ListMembers;
using Microsoft.AspNetCore.Mvc;

namespace KoopApp.Api.Features.Members;

public static class MembersEndpoints
{
    public static IEndpointRouteBuilder MapMembersEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/members").WithTags("Members");

        // Not: "/me" ve "/{id:guid}" çakışmaz (id Guid kısıtlı).
        group.MapGet("/me", async (
                IQueryHandler<GetMyMemberQuery, MemberDto?> handler,
                CancellationToken cancellationToken) =>
                await handler.HandleAsync(new GetMyMemberQuery(), cancellationToken) is { } me
                    ? Results.Ok(me)
                    : Results.NotFound())
            .WithName("GetMyMember")
            .Produces<MemberDto>()
            .Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.MembersRecordsViewOwn);

        group.MapGet("/", async (
                ICurrentUser currentUser,
                IQueryHandler<ListMembersQuery, PagedResult<MemberDto>> handler,
                CancellationToken cancellationToken,
                string? search = null, int page = 1, int pageSize = 20) =>
            {
                if (await ResolveViewAsync(currentUser, cancellationToken) is not { } view)
                {
                    return Forbidden();
                }

                return Results.Ok(await handler.HandleAsync(new ListMembersQuery(view, search, page, pageSize), cancellationToken));
            })
            .WithName("ListMembers")
            .Produces<PagedResult<MemberDto>>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization();

        group.MapGet("/{id:guid}", async (
                Guid id,
                ICurrentUser currentUser,
                IQueryHandler<GetMemberQuery, MemberDto?> handler,
                CancellationToken cancellationToken) =>
            {
                if (await ResolveViewAsync(currentUser, cancellationToken) is not { } view)
                {
                    return Forbidden();
                }

                return await handler.HandleAsync(new GetMemberQuery(id, view), cancellationToken) is { } member
                    ? Results.Ok(member)
                    : Results.NotFound();
            })
            .WithName("GetMember")
            .Produces<MemberDto>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .RequireAuthorization();

        // Önizleme: hiçbir şey yazmaz, ama üye listesinin içeriğini (hangi üye var/yok) açığa vurduğu için aynı izinle korunur.
        group.MapPost("/import/preview", async (
                IFormFile file,
                [FromForm] string openingBalancePeriod,
                IQueryHandler<PreviewMemberImportQuery, MemberImportReport> handler,
                CancellationToken cancellationToken) =>
            {
                await using var stream = file.OpenReadStream();
                var report = await handler.HandleAsync(
                    new PreviewMemberImportQuery(stream, file.FileName, file.Length, openingBalancePeriod), cancellationToken);
                return Results.Ok(report);
            })
            .WithName("PreviewMemberImport")
            .Produces<MemberImportReport>()
            .Produces(StatusCodes.Status400BadRequest)
            .DisableAntiforgery() // Çerez değil Bearer token kullanılır: CSRF riski yok; anti-forgery yalnızca çerezli oturumlar içindir.
            .RequirePermission(Permissions.MembersRecordsImport);

        // Hata varsa 200 + Applied=false döner (hiçbir şey yazılmaz); istemci Applied alanına bakar.
        group.MapPost("/import", async (
                IFormFile file,
                [FromForm] string openingBalancePeriod,
                ICommandHandler<ImportMembersCommand, MemberImportReport> handler,
                CancellationToken cancellationToken) =>
            {
                await using var stream = file.OpenReadStream();
                var report = await handler.HandleAsync(
                    new ImportMembersCommand(stream, file.FileName, file.Length, openingBalancePeriod), cancellationToken);
                return Results.Ok(report);
            })
            .WithName("ImportMembers")
            .Produces<MemberImportReport>()
            .Produces(StatusCodes.Status400BadRequest)
            .DisableAntiforgery()
            .RequirePermission(Permissions.MembersRecordsImport);

        return app;
    }

    /// <summary>
    /// Hangi görünümün verileceği izinden belirlenir: View.All tam, yalnızca View.Basic temel, ikisi de yoksa null (403).
    /// </summary>
    // Neden endpoint'te: aynı uç iki farklı izne (ve iki farklı yanıt biçimine) bağlı; tek izinli RequirePermission yetmez.
    // Kasiyerin "TC/telefon görmez" kısıtı bu kontrolle uygulanır.
    private static async Task<MemberView?> ResolveViewAsync(ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        if (await currentUser.HasPermissionAsync(Permissions.MembersRecordsViewAll, cancellationToken))
        {
            return MemberView.Full;
        }

        return await currentUser.HasPermissionAsync(Permissions.MembersRecordsViewBasic, cancellationToken) ? MemberView.Basic : null;
    }

    private static IResult Forbidden() => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden, title: "Bu işlem için yetkiniz yok.");
}
