using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Users.RemoveRole;

public sealed record RemoveRoleCommand(Guid UserId, Guid RoleId);

public sealed class RemoveRoleValidator : AbstractValidator<RemoveRoleCommand>
{
    public RemoveRoleValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().WithMessage("Kullanıcı gerekli.");
        RuleFor(x => x.RoleId).NotEmpty().WithMessage("Rol gerekli.");
    }
}

/// <summary>
/// Rolü kaldırır. Mali rol da dahil onay BEKLEMEZ (yetki azalır; belge, ilke 9). Son aktif Admin'in Admin rolü kaldırılamaz.
/// Kaldırma sonrası kişinin refresh token'ları iptal edilir.
/// </summary>
internal sealed class RemoveRoleHandler(KoopAppDbContext db, IPermissionService permissions, IAuditEvents audit, TimeProvider time)
    : ICommandHandler<RemoveRoleCommand, UserResult<bool>>
{
    public async Task<UserResult<bool>> HandleAsync(RemoveRoleCommand command, CancellationToken cancellationToken)
    {
        await using var transaction = await AccessSupport.BeginLockedAsync(db, cancellationToken);

        if (!await db.Users.AnyAsync(u => u.Id == command.UserId, cancellationToken))
        {
            return UserResult<bool>.Fail(UserFailure.UserNotFound);
        }

        var roles = await AccessSupport.LoadRolesAsync(db, cancellationToken);
        if (!roles.TryGetValue(command.RoleId, out var role))
        {
            return UserResult<bool>.Fail(UserFailure.RoleNotFound);
        }

        var assignment = await db.UserRoles.SingleOrDefaultAsync(ur => ur.UserId == command.UserId && ur.RoleId == command.RoleId, cancellationToken);
        if (assignment is null)
        {
            return UserResult<bool>.Fail(UserFailure.RoleNotAssigned);
        }

        if (role.IsAdmin && !await AccessSupport.AnotherActiveAdminRemainsAsync(db, roles, command.UserId, command.RoleId, cancellationToken))
        {
            return UserResult<bool>.Fail(UserFailure.LastAdmin);
        }

        db.UserRoles.Remove(assignment);
        await AccessSupport.RevokeRefreshTokensAsync(db, command.UserId, time.GetUtcNow().UtcDateTime, cancellationToken);
        audit.Record(db, AuditActions.RoleRemoved, AuditEntityTypes.User, command.UserId.ToString(), AuditCategory.Technical,
            new { RoleId = role.Id, RoleName = role.Name });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        permissions.InvalidateAll();
        return UserResult<bool>.Ok(true);
    }
}
