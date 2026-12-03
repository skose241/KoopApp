using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Auth;

/// <summary>Şifre belirleme jetonu + yeni şifre (hem aktivasyon hem sıfırlama).</summary>
public sealed record SetPasswordCommand(string PasswordSetupToken, string NewPassword);

public sealed class SetPasswordValidator : AbstractValidator<SetPasswordCommand>
{
    public SetPasswordValidator()
    {
        RuleFor(x => x.PasswordSetupToken).NotEmpty().WithMessage("Şifre belirleme jetonu gerekli.").MaximumLength(256);
        RuleFor(x => x.NewPassword).NewPasswordFormat();
    }
}

internal sealed class SetPasswordHandler(
    KoopAppDbContext db,
    UserManager<ApplicationUser> userManager,
    IAuthSessionIssuer sessions,
    IAuditEvents audit,
    INationalIdProtector protector,
    ILoginThrottle throttle,
    TimeProvider time) : ICommandHandler<SetPasswordCommand, AuthResult<AuthSessionResponse>>
{
    public async Task<AuthResult<AuthSessionResponse>> HandleAsync(SetPasswordCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var tokenHash = RefreshToken.Hash(command.PasswordSetupToken);
        var challenge = await db.OtpChallenges.AsNoTracking().FirstOrDefaultAsync(c => c.SetupTokenHash == tokenHash, cancellationToken);
        if (challenge is not { UserId: { } userId } || !challenge.IsSetupTokenUsable(now))
        {
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCode);
        }

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        var statusOk = challenge.Purpose == OtpPurpose.Activation
            ? user?.AccountStatus == AccountStatus.PendingActivation
            : user?.AccountStatus is AccountStatus.Active or AccountStatus.PasswordResetRequired;
        if (user is not { IsActive: true } || !statusOk)
        {
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCode);
        }

        // Şifre kuralları: yanlışsa jeton TÜKETİLMEZ (kullanıcı süresi içinde başka bir şifre deneyebilsin).
        var nationalId = user.NationalIdEncrypted is null ? null : protector.Decrypt(user.NationalIdEncrypted);
        var errors = PasswordPolicy.Validate(command.NewPassword, nationalId, user.PhoneNumber);
        if (errors.Count > 0)
        {
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.PasswordRejected, errors);
        }

        // Kimlik doğrulama hattı da çalışsın (Identity doğrulayıcıları), ama kaydı kendimiz yaparız: şifre, jeton tüketimi,
        // refresh token iptali ve audit TEK transaction'da yazılsın.
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, user, command.NewPassword);
            if (!result.Succeeded)
            {
                return AuthResult<AuthSessionResponse>.Fail(AuthFailure.PasswordRejected, result.Errors.Select(e => e.Description).ToList());
            }
        }

        // Jetonu atomik tüket: aynı jetonla eşzamanlı iki istekten yalnızca biri devam eder.
        var claimed = await RawSql.ExecuteAsync(db, """
            UPDATE "OtpChallenges" SET "SetupTokenUsedAtUtc" = @now
            WHERE "Id" = @id AND "SetupTokenUsedAtUtc" IS NULL AND "SetupTokenExpiresAtUtc" > @now
            RETURNING 1
            """, cancellationToken, ("id", challenge.Id), ("now", now));
        if (claimed != 1)
        {
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCode);
        }

        var wasReset = user.AccountStatus != AccountStatus.PendingActivation;
        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, command.NewPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.AccountStatus = AccountStatus.Active;
        user.ConsecutiveLockoutCount = 0;
        // Kilit/sayaç da sıfırlanır: PIN'ini unutan kullanıcı OTP sahibi olduğunu kanıtladı.
        await throttle.ResetAllAsync(user.NationalIdHash ?? string.Empty, cancellationToken);

        if (wasReset)
        {
            // Şifre sıfırlanınca tüm oturumlar kapanır: şifreyi unutma sebebi hesabın ele geçirilmesi olabilir.
            await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
        }

        audit.Record(db, wasReset ? AuditActions.PasswordReset : AuditActions.ActivationCompleted, AuditEntityTypes.User, user.Id.ToString(),
            AuditCategory.Technical, null, user.Id);
        var session = sessions.Issue(user);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Kullanıcı satırı aynı anda başka bir işlemle değişti (eşzamanlılık): 500 yerine başarısız say, kullanıcı yeniden dener.
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCode);
        }

        return AuthResult<AuthSessionResponse>.Ok(session);
    }
}
