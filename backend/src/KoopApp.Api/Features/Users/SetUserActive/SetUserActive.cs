using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Users.SetUserActive;

public sealed record DeactivateUserCommand(Guid UserId);

public sealed record ActivateUserCommand(Guid UserId);

/// <param name="IsActive">İşlemden sonraki durum (zaten o durumdaysa işlem etkisizdir ve yine başarılı döner).</param>
public sealed record UserActiveStatus(Guid UserId, bool IsActive);

public sealed class DeactivateUserValidator : AbstractValidator<DeactivateUserCommand>
{
    public DeactivateUserValidator() => RuleFor(x => x.UserId).NotEmpty().WithMessage("Kullanıcı gerekli.");
}

public sealed class ActivateUserValidator : AbstractValidator<ActivateUserCommand>
{
    public ActivateUserValidator() => RuleFor(x => x.UserId).NotEmpty().WithMessage("Kullanıcı gerekli.");
}

/// <summary>
/// Kişiyi pasifleştirir: giriş yapamaz (giriş yanıtı kayıtsız TC ile aynı 401), izni kalmaz, refresh token'ları iptal edilir.
/// Kişi aynı zamanda üyeyse üyelik kaydı da pasif olur. Son aktif Admin pasifleştirilemez.
/// </summary>
internal sealed class DeactivateUserHandler(KoopAppDbContext db, IPermissionService permissions, IAuditEvents audit, TimeProvider time)
    : ICommandHandler<DeactivateUserCommand, UserResult<UserActiveStatus>>
{
    public async Task<UserResult<UserActiveStatus>> HandleAsync(DeactivateUserCommand command, CancellationToken cancellationToken)
    {
        await using var transaction = await AccessSupport.BeginLockedAsync(db, cancellationToken);

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == command.UserId, cancellationToken);
        if (user is null)
        {
            return UserResult<UserActiveStatus>.Fail(UserFailure.UserNotFound);
        }

        var member = await db.Members.SingleOrDefaultAsync(m => m.UserId == user.Id, cancellationToken);
        if (!user.IsActive && (member is null || !member.IsActive))
        {
            return UserResult<UserActiveStatus>.Ok(new UserActiveStatus(user.Id, false)); // zaten pasif
        }

        var roles = await AccessSupport.LoadRolesAsync(db, cancellationToken);
        if (!await AccessSupport.AnotherActiveAdminRemainsAsync(db, roles, user.Id, removedRoleId: null, cancellationToken))
        {
            return UserResult<UserActiveStatus>.Fail(UserFailure.LastAdmin);
        }

        user.IsActive = false;
        if (member is not null)
        {
            member.IsActive = false;
        }

        await AccessSupport.RevokeRefreshTokensAsync(db, user.Id, time.GetUtcNow().UtcDateTime, cancellationToken);
        audit.Record(db, AuditActions.UserDeactivated, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical, null);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        permissions.InvalidateAll();
        return UserResult<UserActiveStatus>.Ok(new UserActiveStatus(user.Id, false));
    }
}

/// <summary>Pasif kişiyi yeniden aktifleştirir (pasifleştirme ile AYNI izin: Members.Records.Deactivate; belgede ayrı izin yok).</summary>
internal sealed class ActivateUserHandler(KoopAppDbContext db, IPermissionService permissions, IAuditEvents audit)
    : ICommandHandler<ActivateUserCommand, UserResult<UserActiveStatus>>
{
    public async Task<UserResult<UserActiveStatus>> HandleAsync(ActivateUserCommand command, CancellationToken cancellationToken)
    {
        await using var transaction = await AccessSupport.BeginLockedAsync(db, cancellationToken);

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == command.UserId, cancellationToken);
        if (user is null)
        {
            return UserResult<UserActiveStatus>.Fail(UserFailure.UserNotFound);
        }

        var member = await db.Members.SingleOrDefaultAsync(m => m.UserId == user.Id, cancellationToken);
        if (user.IsActive && (member is null || member.IsActive))
        {
            return UserResult<UserActiveStatus>.Ok(new UserActiveStatus(user.Id, true)); // zaten aktif
        }

        user.IsActive = true;
        if (member is not null)
        {
            member.IsActive = true;
        }

        audit.Record(db, AuditActions.UserActivated, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical, null);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        permissions.InvalidateAll();
        return UserResult<UserActiveStatus>.Ok(new UserActiveStatus(user.Id, true));
    }
}
