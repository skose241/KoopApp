using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Features.Users.AssignRole;
using KoopApp.Api.Features.Users.CreateStaffAccount;
using KoopApp.Api.Features.Users.GetUser;
using KoopApp.Api.Features.Users.ListUsers;
using KoopApp.Api.Features.Users.PhoneChange;
using KoopApp.Api.Features.Users.PhoneChangeLookup;
using KoopApp.Api.Features.Users.RemoveRole;
using KoopApp.Api.Features.Users.RoleProposals;
using KoopApp.Api.Features.Users.SetUserActive;

namespace KoopApp.Api.Features.Users;

public sealed record CreateStaffAccountRequest(string NationalId, string FullName, string PhoneNumber);

public sealed record AssignRoleRequest(Guid RoleId);

public sealed record StartPhoneChangeRequest(string NewPhoneNumber);

public sealed record VerifyPhoneChangeRequest(string NewPhoneNumber, string Code);

public static class UsersEndpoints
{
    public static IEndpointRouteBuilder MapUsersEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/users").WithTags("Users");

        // --- Kullanıcı ve rol yönetimi (Users.Roles.Manage = Admin) ---
        users.MapGet("/", async (
                IQueryHandler<ListUsersQuery, PagedResult<UserListItem>> handler,
                CancellationToken cancellationToken,
                string? search = null, Guid? roleId = null, int page = 1, int pageSize = 20) =>
                TypedResults.Ok(await handler.HandleAsync(new ListUsersQuery(search, roleId, page, pageSize), cancellationToken)))
            .WithName("ListUsers").WithSummary("Kullanıcı listesi: ad, maskeli TC, roller, durum, bekleyen rol önerileri (telefon yok).")
            .Produces<PagedResult<UserListItem>>().Produces(StatusCodes.Status400BadRequest)
            .RequirePermission(Permissions.UsersRolesManage);

        users.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetUserQuery, UserListItem?> handler, CancellationToken cancellationToken) =>
                await handler.HandleAsync(new GetUserQuery(id), cancellationToken) is { } user ? Results.Ok(user) : UserProblems.Problem(UserFailure.UserNotFound))
            .WithName("GetUser").WithSummary("Tek kullanıcı (liste satırıyla aynı biçim).")
            .Produces<UserListItem>().Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.UsersRolesManage);

        users.MapPost("/", async (
                CreateStaffAccountRequest r,
                ICommandHandler<CreateStaffAccountCommand, UserResult<Guid>> handler,
                IQueryHandler<GetUserQuery, UserListItem?> reader,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(new CreateStaffAccountCommand(r.NationalId, r.FullName, r.PhoneNumber), cancellationToken);
                if (!result.Succeeded)
                {
                    return UserProblems.Problem(result.Failure);
                }

                var created = await reader.HandleAsync(new GetUserQuery(result.Value), cancellationToken);
                return Results.Created($"/api/users/{result.Value}", created);
            })
            .WithName("CreateStaffAccount")
            .WithSummary("Personel hesabı aç (aktive edilmemiş, rolsüz). Kişi mevcut ilk giriş akışıyla kendi PIN'ini belirler.")
            .Produces<UserListItem>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.UsersRolesManage);

        users.MapPost("/{id:guid}/roles", async (
                Guid id, AssignRoleRequest r,
                ICommandHandler<AssignRoleCommand, UserResult<RoleAssignmentResult>> handler,
                CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new AssignRoleCommand(id, r.RoleId), cancellationToken), Results.Ok))
            .WithName("AssignRole")
            .WithSummary("Rol ata. Mali olmayan rol doğrudan atanır (Assigned); mali rol için yalnızca ÖNERİ oluşur (ProposalCreated), Yönetim Kurulu onaylayınca geçerli olur.")
            .Produces<RoleAssignmentResult>().Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.UsersRolesManage);

        users.MapDelete("/{id:guid}/roles/{roleId:guid}", async (
                Guid id, Guid roleId, ICommandHandler<RemoveRoleCommand, UserResult<bool>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new RemoveRoleCommand(id, roleId), cancellationToken), _ => Results.NoContent()))
            .WithName("RemoveRole")
            .WithSummary("Rolü kaldır (mali rol dahil onay beklemez). Son aktif Admin'in Admin rolü kaldırılamaz. Refresh token'lar iptal edilir.")
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.UsersRolesManage);

        // --- Pasifleştirme / aktifleştirme (Members.Records.Deactivate = Yönetim Kurulu, Admin) ---
        users.MapPost("/{id:guid}/deactivate", async (
                Guid id, ICommandHandler<DeactivateUserCommand, UserResult<UserActiveStatus>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new DeactivateUserCommand(id), cancellationToken), Results.Ok))
            .WithName("DeactivateUser")
            .WithSummary("Kişiyi pasifleştir (üyeyse üyelik kaydı da). Giriş kapanır, refresh token'lar iptal edilir. Son aktif Admin pasifleştirilemez.")
            .Produces<UserActiveStatus>().Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.MembersRecordsDeactivate);

        users.MapPost("/{id:guid}/activate", async (
                Guid id, ICommandHandler<ActivateUserCommand, UserResult<UserActiveStatus>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new ActivateUserCommand(id), cancellationToken), Results.Ok))
            .WithName("ActivateUser")
            .WithSummary("Pasif kişiyi yeniden aktifleştir (pasifleştirmeyle aynı izin).")
            .Produces<UserActiveStatus>().Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.MembersRecordsDeactivate);

        // --- Telefon değişikliği (Members.Phone.Change = Çalışan, Muhasebe; Admin'de YOK) ---
        users.MapGet("/phone-change-lookup", async (
                IQueryHandler<PhoneChangeLookupQuery, IReadOnlyList<PhoneChangeLookupItem>> handler,
                CancellationToken cancellationToken, string? search = null) =>
                TypedResults.Ok(await handler.HandleAsync(new PhoneChangeLookupQuery(search), cancellationToken)))
            .WithName("PhoneChangeLookup")
            .WithSummary("Telefonu değişecek kişiyi (üye ya da personel) ad, üye kodu ya da tam TC ile ara. En fazla 20 sonuç; boş aramada sonuç yok; telefon/rol yok.")
            .Produces<IReadOnlyList<PhoneChangeLookupItem>>().Produces(StatusCodes.Status400BadRequest)
            .RequirePermission(Permissions.MembersPhoneChange);

        users.MapPost("/{id:guid}/phone-change/start", async (
                Guid id, StartPhoneChangeRequest r,
                ICommandHandler<StartPhoneChangeCommand, UserResult<PhoneChangeStarted>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new StartPhoneChangeCommand(id, r.NewPhoneNumber), cancellationToken), Results.Ok))
            .WithName("StartPhoneChange")
            .WithSummary("Telefon değişikliğini başlat: YENİ telefona SMS kodu gider.")
            .Produces<PhoneChangeStarted>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict).Produces(StatusCodes.Status429TooManyRequests).Produces(StatusCodes.Status503ServiceUnavailable)
            .RequirePermission(Permissions.MembersPhoneChange);

        users.MapPost("/{id:guid}/phone-change/verify", async (
                Guid id, VerifyPhoneChangeRequest r,
                ICommandHandler<VerifyPhoneChangeCommand, UserResult<PhoneChangeCompleted>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new VerifyPhoneChangeCommand(id, r.NewPhoneNumber, r.Code), cancellationToken), Results.Ok))
            .WithName("VerifyPhoneChange")
            .WithSummary("Kodu doğrula; telefon değişir. Aktif hesapta eski telefona bildirim gider ve 72 saat 'PIN'imi unuttum' beklemesi başlar.")
            .Produces<PhoneChangeCompleted>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.MembersPhoneChange);

        // --- Mali rol önerileri ---
        var proposals = app.MapGroup("/api/role-proposals").WithTags("RoleProposals");

        // Liste iki izinden biriyle görülür: Admin (kendi önerilerini izler) ya da Yönetim Kurulu (onay ekranı). Tek izinli RequirePermission yetmez.
        proposals.MapGet("/", async (
                ICurrentUser currentUser,
                IQueryHandler<ListRoleProposalsQuery, PagedResult<RoleProposalItem>> handler,
                CancellationToken cancellationToken,
                ProposalStatus? status = null, int page = 1, int pageSize = 20) =>
            {
                if (!await currentUser.HasPermissionAsync(Permissions.UsersRolesManage, cancellationToken)
                    && !await currentUser.HasPermissionAsync(Permissions.UsersRolesApproveFinancial, cancellationToken))
                {
                    return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Bu işlem için yetkiniz yok.");
                }

                return Results.Ok(await handler.HandleAsync(new ListRoleProposalsQuery(status, page, pageSize), cancellationToken));
            })
            .WithName("ListRoleProposals").WithSummary("Mali rol önerileri (status verilmezse hepsi; onay bekleyenler için status=Pending).")
            .Produces<PagedResult<RoleProposalItem>>().Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized).Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization();

        proposals.MapPost("/{id:guid}/approve", async (
                Guid id, ICommandHandler<ApproveRoleProposalCommand, UserResult<bool>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new ApproveRoleProposalCommand(id), cancellationToken), _ => Results.NoContent()))
            .WithName("ApproveRoleProposal")
            .WithSummary("Öneriyi onayla; rol atanır. Admin–mali birleşimi onay anında yeniden denetlenir (409).")
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.UsersRolesApproveFinancial);

        proposals.MapPost("/{id:guid}/reject", async (
                Guid id, ICommandHandler<RejectRoleProposalCommand, UserResult<bool>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new RejectRoleProposalCommand(id), cancellationToken), _ => Results.NoContent()))
            .WithName("RejectRoleProposal").WithSummary("Öneriyi reddet (rol atanmaz).")
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.UsersRolesApproveFinancial);

        proposals.MapPost("/{id:guid}/withdraw", async (
                Guid id, ICommandHandler<WithdrawRoleProposalCommand, UserResult<bool>> handler, CancellationToken cancellationToken) =>
                UserProblems.ToHttp(await handler.HandleAsync(new WithdrawRoleProposalCommand(id), cancellationToken), _ => Results.NoContent()))
            .WithName("WithdrawRoleProposal").WithSummary("Bekleyen öneriyi geri çek (Admin).")
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.UsersRolesManage);

        return app;
    }
}
