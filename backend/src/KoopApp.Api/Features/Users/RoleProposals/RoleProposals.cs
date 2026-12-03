using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Users.RoleProposals;

/// <summary>Öneri satırı (Yönetim Kurulu onay ekranı ve Admin geçmişi). TC yalnızca maskeli; telefon yok.</summary>
public sealed record RoleProposalItem(
    Guid Id,
    Guid TargetUserId,
    string TargetFullName,
    string? TargetNationalIdMasked,
    IReadOnlyList<string> TargetCurrentRoleNames,
    Guid RoleId,
    string RoleName,
    string RoleDisplayName,
    Guid ProposedByUserId,
    string ProposedByName,
    DateTime ProposedAtUtc,
    ProposalStatus Status,
    Guid? DecidedByUserId,
    string? DecidedByName,
    DateTime? DecidedAtUtc);

public sealed record ListRoleProposalsQuery(ProposalStatus? Status, int Page, int PageSize);

public sealed class ListRoleProposalsValidator : AbstractValidator<ListRoleProposalsQuery>
{
    public const int MaxPageSize = 100;

    public ListRoleProposalsValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("Sayfa 1 veya daha büyük olmalı.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize).WithMessage($"Sayfa boyutu 1 ile {MaxPageSize} arasında olmalı.");
    }
}

public sealed class ListRoleProposalsHandler(KoopAppDbContext db, INationalIdProtector protector)
    : IQueryHandler<ListRoleProposalsQuery, PagedResult<RoleProposalItem>>
{
    public async Task<PagedResult<RoleProposalItem>> HandleAsync(ListRoleProposalsQuery query, CancellationToken cancellationToken)
    {
        var proposals = db.RoleAssignmentProposals.AsNoTracking();
        if (query.Status is { } status)
        {
            proposals = proposals.Where(p => p.Status == status);
        }

        var total = await proposals.CountAsync(cancellationToken);
        var page = await (
            from p in proposals
            join target in db.Users on p.TargetUserId equals target.Id
            join proposer in db.Users on p.ProposedByUserId equals proposer.Id
            join decider in db.Users on p.DecidedByUserId equals decider.Id into deciders
            from decider in deciders.DefaultIfEmpty()
            orderby p.ProposedAtUtc descending, p.Id
            select new
            {
                p.Id, p.TargetUserId, TargetName = target.FullName, target.NationalIdEncrypted, p.RoleId,
                p.ProposedByUserId, ProposerName = proposer.FullName, p.ProposedAtUtc, p.Status,
                p.DecidedByUserId, DeciderName = decider != null ? decider.FullName : null, p.DecidedAtUtc,
            })
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var roles = await AccessSupport.LoadRolesAsync(db, cancellationToken);
        var targetIds = page.Select(x => x.TargetUserId).Distinct().ToList();
        var currentRoles = (await db.UserRoles.AsNoTracking().Where(ur => targetIds.Contains(ur.UserId)).ToListAsync(cancellationToken))
            .ToLookup(ur => ur.UserId, ur => ur.RoleId);

        var items = page.Select(x =>
        {
            var role = roles[x.RoleId];
            return new RoleProposalItem(
                x.Id, x.TargetUserId, x.TargetName,
                x.NationalIdEncrypted is null ? null : protector.Mask(protector.Decrypt(x.NationalIdEncrypted)),
                currentRoles[x.TargetUserId].Where(roles.ContainsKey).Select(id => roles[id].DisplayName).Order(StringComparer.CurrentCulture).ToList(),
                x.RoleId, role.Name, role.DisplayName, x.ProposedByUserId, x.ProposerName, x.ProposedAtUtc, x.Status,
                x.DecidedByUserId, x.DeciderName, x.DecidedAtUtc);
        }).ToList();

        return new PagedResult<RoleProposalItem>(items, query.Page, query.PageSize, total);
    }
}

public sealed record ApproveRoleProposalCommand(Guid ProposalId);

public sealed record RejectRoleProposalCommand(Guid ProposalId);

public sealed record WithdrawRoleProposalCommand(Guid ProposalId);

public sealed class ApproveRoleProposalValidator : AbstractValidator<ApproveRoleProposalCommand>
{
    public ApproveRoleProposalValidator() => RuleFor(x => x.ProposalId).NotEmpty().WithMessage("Öneri gerekli.");
}

public sealed class RejectRoleProposalValidator : AbstractValidator<RejectRoleProposalCommand>
{
    public RejectRoleProposalValidator() => RuleFor(x => x.ProposalId).NotEmpty().WithMessage("Öneri gerekli.");
}

public sealed class WithdrawRoleProposalValidator : AbstractValidator<WithdrawRoleProposalCommand>
{
    public WithdrawRoleProposalValidator() => RuleFor(x => x.ProposalId).NotEmpty().WithMessage("Öneri gerekli.");
}

/// <summary>
/// Öneriyi onaylar ve rolü atar (belge, ilke 9). Admin–mali birleşimi ONAY ANINDA YENİDEN denetlenir: öneri beklerken kişiye Admin
/// rolü verildiyse onay reddedilir (409, öneri beklemede kalır; kurul reddedebilir, Admin geri çekebilir).
/// </summary>
internal sealed class ApproveRoleProposalHandler(
    KoopAppDbContext db, ICurrentUser currentUser, IPermissionService permissions, IAuditEvents audit, TimeProvider time)
    : ICommandHandler<ApproveRoleProposalCommand, UserResult<bool>>
{
    public async Task<UserResult<bool>> HandleAsync(ApproveRoleProposalCommand command, CancellationToken cancellationToken)
    {
        await using var transaction = await AccessSupport.BeginLockedAsync(db, cancellationToken);

        var proposal = await db.RoleAssignmentProposals.SingleOrDefaultAsync(p => p.Id == command.ProposalId, cancellationToken);
        if (proposal is null)
        {
            return UserResult<bool>.Fail(UserFailure.ProposalNotFound);
        }

        if (proposal.Status != ProposalStatus.Pending)
        {
            return UserResult<bool>.Fail(UserFailure.ProposalNotPending);
        }

        if (!await db.Users.AnyAsync(u => u.Id == proposal.TargetUserId, cancellationToken))
        {
            return UserResult<bool>.Fail(UserFailure.UserNotFound);
        }

        var roles = await AccessSupport.LoadRolesAsync(db, cancellationToken);
        if (!roles.TryGetValue(proposal.RoleId, out var role))
        {
            return UserResult<bool>.Fail(UserFailure.RoleNotFound);
        }

        if (role.Kind.IsContradictory)
        {
            return UserResult<bool>.Fail(UserFailure.RoleUnassignable);
        }

        var currentRoleIds = await db.UserRoles.Where(ur => ur.UserId == proposal.TargetUserId).Select(ur => ur.RoleId).ToListAsync(cancellationToken);
        if (currentRoleIds.Contains(role.Id))
        {
            return UserResult<bool>.Fail(UserFailure.RoleAlreadyAssigned);
        }

        // Önerinin yapıldığı andaki durum değişmiş olabilir (ör. kişiye Admin rolü verildi): kural ONAY ANINDA tekrar denetlenir.
        if (RoleClassification.WouldCombineAdminWithFinancial(
                currentRoleIds.Where(roles.ContainsKey).Select(id => roles[id].Kind), role.Kind))
        {
            return UserResult<bool>.Fail(UserFailure.AdminFinancialConflict);
        }

        var decider = currentUser.UserId ?? throw new InvalidOperationException("Kimliği doğrulanmış kullanıcı yok.");
        proposal.Status = ProposalStatus.Approved;
        proposal.DecidedByUserId = decider;
        proposal.DecidedAtUtc = time.GetUtcNow().UtcDateTime;
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = proposal.TargetUserId, RoleId = role.Id });
        audit.Record(db, AuditActions.RoleProposalApproved, AuditEntityTypes.RoleProposal, proposal.Id.ToString(), AuditCategory.Technical,
            new { ProposalId = proposal.Id, proposal.TargetUserId, RoleId = role.Id, RoleName = role.Name, proposal.ProposedByUserId });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        permissions.InvalidateAll();
        return UserResult<bool>.Ok(true);
    }
}

internal sealed class RejectRoleProposalHandler(KoopAppDbContext db, ICurrentUser currentUser, IAuditEvents audit, TimeProvider time)
    : ICommandHandler<RejectRoleProposalCommand, UserResult<bool>>
{
    public Task<UserResult<bool>> HandleAsync(RejectRoleProposalCommand command, CancellationToken cancellationToken)
        => RoleProposalDecision.CloseAsync(db, currentUser, audit, time, command.ProposalId, ProposalStatus.Rejected, AuditActions.RoleProposalRejected, cancellationToken);
}

internal sealed class WithdrawRoleProposalHandler(KoopAppDbContext db, ICurrentUser currentUser, IAuditEvents audit, TimeProvider time)
    : ICommandHandler<WithdrawRoleProposalCommand, UserResult<bool>>
{
    public Task<UserResult<bool>> HandleAsync(WithdrawRoleProposalCommand command, CancellationToken cancellationToken)
        => RoleProposalDecision.CloseAsync(db, currentUser, audit, time, command.ProposalId, ProposalStatus.Withdrawn, AuditActions.RoleProposalWithdrawn, cancellationToken);
}

internal static class RoleProposalDecision
{
    /// <summary>Bekleyen öneriyi reddeder ya da geri çeker (ikisi de rol atamaz; yalnızca durumu kapatır).</summary>
    public static async Task<UserResult<bool>> CloseAsync(
        KoopAppDbContext db, ICurrentUser currentUser, IAuditEvents audit, TimeProvider time,
        Guid proposalId, ProposalStatus newStatus, string auditAction, CancellationToken cancellationToken)
    {
        await using var transaction = await AccessSupport.BeginLockedAsync(db, cancellationToken);

        var proposal = await db.RoleAssignmentProposals.SingleOrDefaultAsync(p => p.Id == proposalId, cancellationToken);
        if (proposal is null)
        {
            return UserResult<bool>.Fail(UserFailure.ProposalNotFound);
        }

        if (proposal.Status != ProposalStatus.Pending)
        {
            return UserResult<bool>.Fail(UserFailure.ProposalNotPending);
        }

        proposal.Status = newStatus;
        proposal.DecidedByUserId = currentUser.UserId ?? throw new InvalidOperationException("Kimliği doğrulanmış kullanıcı yok.");
        proposal.DecidedAtUtc = time.GetUtcNow().UtcDateTime;
        audit.Record(db, auditAction, AuditEntityTypes.RoleProposal, proposal.Id.ToString(), AuditCategory.Technical,
            new { ProposalId = proposal.Id, proposal.TargetUserId, proposal.RoleId, proposal.ProposedByUserId });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return UserResult<bool>.Ok(true);
    }
}
