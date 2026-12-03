using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Members.GetMember;

public sealed record GetMemberQuery(Guid Id, MemberView View);

/// <summary>Bulunamazsa null döner (endpoint 404 yapar).</summary>
public sealed class GetMemberHandler(KoopAppDbContext db, INationalIdProtector protector)
    : IQueryHandler<GetMemberQuery, MemberDto?>
{
    public async Task<MemberDto?> HandleAsync(GetMemberQuery query, CancellationToken cancellationToken)
    {
        var found = await db.Members.AsNoTracking()
            .Where(m => m.Id == query.Id)
            .Select(m => new { Member = m, m.User!.AccountStatus, m.User.NationalIdEncrypted })
            .SingleOrDefaultAsync(cancellationToken);

        return found is null ? null : MemberMapping.ToDto(found.Member, found.AccountStatus, found.NationalIdEncrypted, query.View, protector);
    }
}
