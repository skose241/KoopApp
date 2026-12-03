using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;

namespace KoopApp.Api.Features.Users.GetUser;

public sealed record GetUserQuery(Guid UserId);

/// <summary>Bulunamazsa null (endpoint 404 yapar).</summary>
public sealed class GetUserHandler(KoopAppDbContext db, INationalIdProtector protector) : IQueryHandler<GetUserQuery, UserListItem?>
{
    public async Task<UserListItem?> HandleAsync(GetUserQuery query, CancellationToken cancellationToken)
        => (await UserListMapping.BuildAsync(db, protector, [query.UserId], cancellationToken)).SingleOrDefault();
}
