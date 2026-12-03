using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Auth;

/// <param name="ClientIp">Kilit anahtarı için normalleştirilmiş istemci IP'si (bkz. IClientIpResolver).</param>
public sealed record LoginCommand(string NationalId, string Password, string ClientIp);

public sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(x => x.NationalId).NationalIdFormat();
        RuleFor(x => x.Password).NotEmpty().WithMessage("Şifre gerekli.")
            .MaximumLength(AuthPolicy.MaxLoginPasswordLength).WithMessage("Şifre geçersiz.");
    }
}

/// <summary>
/// TC + PIN ile giriş. Tasarım ilkeleri:
///  * Yanıt, hesabın var olup olmadığını / durumunu ele vermez: kayıtsız TC, yanlış PIN, pasif hesap, aktive edilmemiş hesap ve
///    PIN'i geçersizleşmiş hesap AYNI 401'i alır; kilit (429) de var olan/olmayan TC için aynıdır.
///  * Sayaçlar veritabanında ATOMİK artırılır; kullanıcı satırı bu akışta izlenip güncellenmez (eşzamanlılık istisnası/500 yok).
/// </summary>
internal sealed class LoginHandler(
    KoopAppDbContext db,
    UserManager<ApplicationUser> userManager,
    INationalIdProtector protector,
    ILoginThrottle throttle,
    IKeyedHasher hasher,
    IAuthSessionIssuer sessions,
    IAuditEvents audit,
    TimeProvider time) : ICommandHandler<LoginCommand, AuthResult<AuthSessionResponse>>
{
    public async Task<AuthResult<AuthSessionResponse>> HandleAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var hash = protector.ComputeLookupHash(command.NationalId);
        var ipHash = hasher.Compute("login-ip", command.ClientIp); // ham IP saklanmaz

        // (TC, IP) çifti ya da TC (geniş sınır) kilitliyken şifre hiç denenmez (doğru PIN bile kabul edilmez) ve sayaç artmaz.
        if (await throttle.GetLockedUntilAsync(hash, ipHash, now, cancellationToken) is { } lockedUntil)
        {
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.LockedOut, retryAfter: lockedUntil - now);
        }

        // Salt okunur yükleme: bu akışta kullanıcı satırı izlenip kaydedilmez.
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NationalIdHash == hash, cancellationToken);

        // Giremeyecek hesaplar (kayıtsız, pasif, aktive edilmemiş, PIN'i geçersiz) için de bir parola doğrulaması yapılır:
        // yanıt süresi hesabın durumunu ele vermesin.
        var eligible = user is { IsActive: true, AccountStatus: AccountStatus.Active, PasswordHash: not null };
        var passwordOk = false;
        if (eligible)
        {
            var verification = userManager.PasswordHasher.VerifyHashedPassword(user!, user!.PasswordHash!, command.Password);
            passwordOk = verification != PasswordVerificationResult.Failed;
        }
        else
        {
            _ = userManager.PasswordHasher.VerifyHashedPassword(DummyUser, DummyHash(userManager), command.Password);
        }

        if (!passwordOk)
        {
            return await HandleFailureAsync(user, hash, ipHash, now, cancellationToken);
        }

        await throttle.ResetPairAsync(hash, ipHash, cancellationToken);
        await db.Users.Where(u => u.Id == user!.Id && u.ConsecutiveLockoutCount != 0)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.ConsecutiveLockoutCount, 0), cancellationToken); // başarılı giriş "ardışık" zinciri keser
        audit.Record(db, AuditActions.LoginSucceeded, AuditEntityTypes.User, user!.Id.ToString(), AuditCategory.Technical, null, user.Id);
        var session = sessions.Issue(user);
        await db.SaveChangesAsync(cancellationToken);
        return AuthResult<AuthSessionResponse>.Ok(session);
    }

    private async Task<AuthResult<AuthSessionResponse>> HandleFailureAsync(
        ApplicationUser? user, string hash, string ipHash, DateTime now, CancellationToken cancellationToken)
    {
        var state = await throttle.RegisterFailureAsync(hash, ipHash, now, cancellationToken);

        if (user is not null)
        {
            audit.Record(db, AuditActions.LoginFailed, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical, null, user.Id);

            // Yalnızca TC başına geniş sınırı (tüm IP'ler toplamı) aşan TEK çağrı buraya girer (atomik SQL). (TC, IP) çifti kilidi burayı tetiklemez:
            // aksi halde tek bir IP kurbanın PIN'ini geçersiz kılabilirdi.
            if (state.NationalIdJustLocked)
            {
                var consecutive = (await RawSql.QueryAsync(db,
                    """UPDATE "Users" SET "ConsecutiveLockoutCount" = "ConsecutiveLockoutCount" + 1 WHERE "Id" = @id RETURNING "ConsecutiveLockoutCount" """,
                    r => r.GetInt32(0), cancellationToken, ("id", user.Id))).SingleOrDefault();
                audit.Record(db, AuditActions.AccountLocked, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical,
                    new { ConsecutiveLockoutCount = consecutive }, user.Id);

                // 6 haneli PIN'in güvenliği deneme sınırına dayanır: TC başına geniş sınırın art arda 3 kez dolmasından sonra PIN geçersiz sayılır ve
                // yalnızca OTP ile yeni PIN belirlenebilir. Aksi halde dağıtık saldırgan günlere yayarak kırabilir.
                if (consecutive >= AuthPolicy.MaxConsecutiveLockouts)
                {
                    await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
                        .SetProperty(u => u.AccountStatus, AccountStatus.PasswordResetRequired)
                        .SetProperty(u => u.PasswordHash, (string?)null)
                        .SetProperty(u => u.SecurityStamp, Guid.NewGuid().ToString("N")), cancellationToken);
                    await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAtUtc == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
                    audit.Record(db, AuditActions.PinInvalidated, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical, null, user.Id);
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken); // yalnızca audit satırları eklenir
        return state.LockedUntilUtc is { } until
            ? AuthResult<AuthSessionResponse>.Fail(AuthFailure.LockedOut, retryAfter: until - now)
            : AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
    }

    private static readonly ApplicationUser DummyUser = new();
    private static string? _dummyHash;

    // Gerçek bir hash üretilir (yavaş PBKDF2) ki sahte doğrulama gerçeğiyle aynı sürede çalışsın; bir kez hesaplanıp saklanır.
    private static string DummyHash(UserManager<ApplicationUser> userManager)
        => _dummyHash ??= userManager.PasswordHasher.HashPassword(DummyUser, "dummy-password-for-timing");
}
