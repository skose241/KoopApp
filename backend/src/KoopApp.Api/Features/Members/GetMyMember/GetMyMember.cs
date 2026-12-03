using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Members.GetMyMember;

public sealed record GetMyMemberQuery;

/// <summary>Giriş yapan kullanıcının kendi üye kaydı. Üye kaydı olmayan kullanıcı (çalışan, admin) için null.</summary>
public sealed class GetMyMemberHandler(KoopAppDbContext db, ICurrentUser currentUser, INationalIdProtector protector)
    : IQueryHandler<GetMyMemberQuery, MemberDto?>
{
    public async Task<MemberDto?> HandleAsync(GetMyMemberQuery query, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new InvalidOperationException("Kimliği doğrulanmış kullanıcı bekleniyordu.");

        var found = await db.Members.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { Member = m, m.User!.AccountStatus, m.User.NationalIdEncrypted })
            .SingleOrDefaultAsync(cancellationToken);

        return found is null ? null : MemberMapping.ToDto(found.Member, found.AccountStatus, found.NationalIdEncrypted, MemberView.Full, protector);
    }
}
