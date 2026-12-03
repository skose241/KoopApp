using System.Text.Json.Serialization;
using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Users.AssignRole;

public sealed record AssignRoleCommand(Guid UserId, Guid RoleId);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RoleAssignmentStatus
{
    /// <summary>Mali olmayan rol: kişiye doğrudan atandı.</summary>
    Assigned,

    /// <summary>Mali rol: yalnızca ÖNERİ oluşturuldu; Yönetim Kurulu onaylayınca geçerli olur.</summary>
    ProposalCreated,
}

/// <param name="ProposalId">Yalnızca ProposalCreated'da dolu.</param>
public sealed record RoleAssignmentResult(RoleAssignmentStatus Status, Guid? ProposalId);

public sealed class AssignRoleValidator : AbstractValidator<AssignRoleCommand>
{
    public AssignRoleValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().WithMessage("Kullanıcı gerekli.");
        RuleFor(x => x.RoleId).NotEmpty().WithMessage("Rol gerekli.");
    }
}

/// <summary>
/// Rol atar. Mali olmayan rol doğrudan atanır; MALİ rol için yalnızca öneri oluşturulur (belge, ilke 9).
/// Admin–mali birleşimi öneri anında da reddedilir (kişinin kendisi için de geçerli).
/// </summary>
internal sealed class AssignRoleHandler(
    KoopAppDbContext db, ICurrentUser currentUser, IPermissionService permissions, IAuditEvents audit, TimeProvider time)
    : ICommandHandler<AssignRoleCommand, UserResult<RoleAssignmentResult>>
{
    public async Task<UserResult<RoleAssignmentResult>> HandleAsync(AssignRoleCommand command, CancellationToken cancellationToken)
    {
        await using var transaction = await AccessSupport.BeginLockedAsync(db, cancellationToken);

        if (!await db.Users.AnyAsync(u => u.Id == command.UserId, cancellationToken))
        {
            return UserResult<RoleAssignmentResult>.Fail(UserFailure.UserNotFound);
        }

        var roles = await AccessSupport.LoadRolesAsync(db, cancellationToken);
        if (!roles.TryGetValue(command.RoleId, out var role))
        {
            return UserResult<RoleAssignmentResult>.Fail(UserFailure.RoleNotFound);
        }

        if (role.Kind.IsContradictory)
        {
            return UserResult<RoleAssignmentResult>.Fail(UserFailure.RoleUnassignable);
        }

        var currentRoleIds = await db.UserRoles.Where(ur => ur.UserId == command.UserId).Select(ur => ur.RoleId).ToListAsync(cancellationToken);
        if (currentRoleIds.Contains(role.Id))
        {
            return UserResult<RoleAssignmentResult>.Fail(UserFailure.RoleAlreadyAssigned);
        }

        // Admin rolü + mali rol aynı kişide birleşemez: hem doğrudan atamada (Admin rolü, mali rolü olan kişiye) hem öneride.
        if (RoleClassification.WouldCombineAdminWithFinancial(
                currentRoleIds.Where(roles.ContainsKey).Select(id => roles[id].Kind), role.Kind))
        {
            return UserResult<RoleAssignmentResult>.Fail(UserFailure.AdminFinancialConflict);
        }

        RoleAssignmentResult result;
        if (role.IsFinancial)
        {
            if (await db.RoleAssignmentProposals.AnyAsync(
                    p => p.TargetUserId == command.UserId && p.RoleId == role.Id && p.Status == ProposalStatus.Pending, cancellationToken))
            {
                return UserResult<RoleAssignmentResult>.Fail(UserFailure.ProposalExists);
            }

            var proposal = new RoleAssignmentProposal
            {
                TargetUserId = command.UserId,
                RoleId = role.Id,
                ProposedByUserId = currentUser.UserId ?? throw new InvalidOperationException("Kimliği doğrulanmış kullanıcı yok."),
                ProposedAtUtc = time.GetUtcNow().UtcDateTime,
            };
            db.RoleAssignmentProposals.Add(proposal);
            audit.Record(db, AuditActions.RoleProposed, AuditEntityTypes.RoleProposal, proposal.Id.ToString(), AuditCategory.Technical,
                new { ProposalId = proposal.Id, TargetUserId = command.UserId, RoleId = role.Id, RoleName = role.Name });
            result = new RoleAssignmentResult(RoleAssignmentStatus.ProposalCreated, proposal.Id);
        }
        else
        {
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = command.UserId, RoleId = role.Id });
            audit.Record(db, AuditActions.RoleAssigned, AuditEntityTypes.User, command.UserId.ToString(), AuditCategory.Technical,
                new { RoleId = role.Id, RoleName = role.Name });
            result = new RoleAssignmentResult(RoleAssignmentStatus.Assigned, null);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return UserResult<RoleAssignmentResult>.Fail(role.IsFinancial ? UserFailure.ProposalExists : UserFailure.RoleAlreadyAssigned);
        }

        await transaction.CommitAsync(cancellationToken);
        permissions.InvalidateAll(); // commit'ten SONRA: önbellek eski (commit edilmemiş) durumla yeniden dolmasın
        return UserResult<RoleAssignmentResult>.Ok(result);
    }
}
