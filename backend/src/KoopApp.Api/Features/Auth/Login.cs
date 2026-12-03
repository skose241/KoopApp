using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Auth;

public sealed record LoginCommand(string NationalId, string Password);

public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.NationalId).NationalIdFormat();
        RuleFor(x => x.Password).NotEmpty().WithMessage("Şifre gerekli.")
            .MaximumLength(AuthPolicy.MaxLoginPasswordLength).WithMessage("Şifre geçersiz.");
    }
}

internal sealed class LoginHandler(
    KoopAppDbContext db,
    UserManager<ApplicationUser> userManager,
    INationalIdProtector protector,
    IAuthSessionIssuer sessions,
    IAuditEvents audit,
    TimeProvider time) : ICommandHandler<LoginCommand, AuthResult<AuthSessionResponse>>
{
    public async Task<AuthResult<AuthSessionResponse>> HandleAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        var hash = protector.ComputeLookupHash(command.NationalId);
        var user = await db.Users.SingleOrDefaultAsync(u => u.NationalIdHash == hash, cancellationToken);

        // Kullanıcı yoksa/giremezse de bir parola doğrulaması yapılır: yanıt süresi "TC kayıtlı mı" bilgisini ele vermesin.
        if (user is null)
        {
            _ = userManager.PasswordHasher.VerifyHashedPassword(DummyUser, DummyHash(userManager), command.Password);
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
        }

        if (user.IsActive && user.AccountStatus == AccountStatus.PasswordResetRequired)
        {
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.PinResetRequired);
        }

        if (!user.IsActive || user.AccountStatus != AccountStatus.Active || user.PasswordHash is null)
        {
            _ = userManager.PasswordHasher.VerifyHashedPassword(DummyUser, DummyHash(userManager), command.Password);
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            // Kilitliyken şifre hiç denenmez (doğru şifre bile kabul edilmez) ve sayaç artmaz.
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.LockedOut);
        }

        if (!await userManager.CheckPasswordAsync(user, command.Password))
        {
            return await HandleFailureAsync(user, cancellationToken);
        }

        user.AccessFailedCount = 0;
        user.ConsecutiveLockoutCount = 0; // başarılı giriş "ardışık" zinciri keser
        audit.Record(db, AuditActions.LoginSucceeded, "User", user.Id.ToString(), AuditCategory.Technical, null, user.Id);
        var session = sessions.Issue(user);
        await db.SaveChangesAsync(cancellationToken);
        return AuthResult<AuthSessionResponse>.Ok(session);
    }

    private async Task<AuthResult<AuthSessionResponse>> HandleFailureAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        audit.Record(db, AuditActions.LoginFailed, "User", user.Id.ToString(), AuditCategory.Technical, null, user.Id);
        await userManager.AccessFailedAsync(user); // Identity: 5. yanlışta LockoutEnd = şimdi + 15 dk, sayaç sıfırlanır

        if (!await userManager.IsLockedOutAsync(user))
        {
            await db.SaveChangesAsync(cancellationToken);
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
        }

        user.ConsecutiveLockoutCount++;
        audit.Record(db, AuditActions.AccountLocked, "User", user.Id.ToString(), AuditCategory.Technical,
            new { user.ConsecutiveLockoutCount }, user.Id);

        // 6 haneli PIN'in güvenliği deneme sınırına dayanır: art arda 3 kilitlemeden sonra PIN geçersiz sayılır ve
        // yalnızca OTP ile yeni PIN belirlenebilir. Aksi halde saldırgan her 15 dk'da 5 deneme ile günlere yayarak kırabilir.
        if (user.ConsecutiveLockoutCount >= AuthPolicy.MaxConsecutiveLockouts)
        {
            user.AccountStatus = AccountStatus.PasswordResetRequired;
            user.PasswordHash = null;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            audit.Record(db, AuditActions.PinInvalidated, "User", user.Id.ToString(), AuditCategory.Technical, null, user.Id);
            await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, time.GetUtcNow().UtcDateTime), cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.PinResetRequired);
        }

        await db.SaveChangesAsync(cancellationToken);
        return AuthResult<AuthSessionResponse>.Fail(AuthFailure.LockedOut);
    }

    private static readonly ApplicationUser DummyUser = new();
    private static string? _dummyHash;

    // Gerçek bir hash üretilir (yavaş PBKDF2) ki sahte doğrulama gerçeğiyle aynı sürede çalışsın; bir kez hesaplanıp saklanır.
    private static string DummyHash(UserManager<ApplicationUser> userManager)
        => _dummyHash ??= userManager.PasswordHasher.HashPassword(DummyUser, "dummy-password-for-timing");
}
