using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Auth;

public sealed record RefreshCommand(string RefreshToken);

public sealed class RefreshValidator : AbstractValidator<RefreshCommand>
{
    public RefreshValidator() => RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(256).WithMessage("Yenileme jetonu geçersiz.");
}

/// <summary>Refresh token döndürme (rotation): her kullanımda yeni token verilir, eskisi bir daha geçmez.</summary>
internal sealed class RefreshHandler(KoopAppDbContext db, IAuthSessionIssuer sessions, IAuditEvents audit, TimeProvider time)
    : ICommandHandler<RefreshCommand, AuthResult<AuthSessionResponse>>
{
    public async Task<AuthResult<AuthSessionResponse>> HandleAsync(RefreshCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var hash = RefreshToken.Hash(command.RefreshToken);
        var token = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (token is null)
        {
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
        }

        switch (token.Evaluate(now))
        {
            case RefreshTokenState.Reused:
                return await RevokeFamilyAsync(token, now, cancellationToken);
            case RefreshTokenState.Expired:
                return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
        }

        // Atomik "kullanıldı" işareti: iki eşzamanlı istek aynı token'ı sunarsa yalnızca biri 1 satır günceller,
        // diğeri 0 görür ve yeniden kullanım sayılır (aile iptali). Okuyup sonra yazmak bu yarışı kaçırırdı.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == token.Id && t.UsedAtUtc == null && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);
        if (claimed == 0)
        {
            return await RevokeFamilyAsync(token, now, cancellationToken);
        }

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == token.UserId, cancellationToken);
        if (user is not { IsActive: true, AccountStatus: Identity.AccountStatus.Active })
        {
            // Pasif/PIN'i geçersizleşmiş kullanıcı oturumu yenileyemez; ailenin kalanı da kapatılır.
            await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
            return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
        }

        var session = sessions.Issue(user, token.FamilyId, token.FamilyExpiresAtUtc);
        await db.SaveChangesAsync(cancellationToken);
        return AuthResult<AuthSessionResponse>.Ok(session);
    }

    private async Task<AuthResult<AuthSessionResponse>> RevokeFamilyAsync(RefreshToken token, DateTime now, CancellationToken cancellationToken)
    {
        // Çalınma tespiti: kullanılmış/iptal edilmiş token tekrar geldi -> meşru kullanıcı ile saldırgan aynı aileyi paylaşıyor olabilir.
        // Hangisinin meşru olduğu bilinemez; ailenin tamamı iptal edilir, kullanıcı yeniden giriş yapar.
        await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
        audit.Record(db, AuditActions.RefreshTokenReuseDetected, AuditEntityTypes.User, token.UserId.ToString(), AuditCategory.Technical,
            new { token.FamilyId }, token.UserId);
        await db.SaveChangesAsync(cancellationToken);
        return AuthResult<AuthSessionResponse>.Fail(AuthFailure.InvalidCredentials);
    }
}
