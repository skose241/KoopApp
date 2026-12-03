using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Auth;

public sealed record LogoutCommand(string RefreshToken);

public sealed class LogoutValidator : AbstractValidator<LogoutCommand>
{
    public LogoutValidator() => RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(256).WithMessage("Yenileme jetonu geçersiz.");
}

/// <summary>Oturumu (refresh token ailesini) iptal eder. Bilinmeyen token da başarılı sayılır (idempotent).</summary>
// Access token süresi dolmuş olsa bile çıkış yapılabilsin diye endpoint Bearer istemez; refresh token'ın kendisi yetkidir.
internal sealed class LogoutHandler(KoopAppDbContext db, IAuditEvents audit, TimeProvider time) : ICommandHandler<LogoutCommand, bool>
{
    public async Task<bool> HandleAsync(LogoutCommand command, CancellationToken cancellationToken)
    {
        var hash = RefreshToken.Hash(command.RefreshToken);
        var token = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (token is null)
        {
            return true;
        }

        var now = time.GetUtcNow().UtcDateTime;
        await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
        audit.Record(db, AuditActions.Logout, AuditEntityTypes.User, token.UserId.ToString(), AuditCategory.Technical, null, token.UserId);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
