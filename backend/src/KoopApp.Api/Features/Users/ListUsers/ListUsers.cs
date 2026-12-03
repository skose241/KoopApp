using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Users.ListUsers;

/// <param name="Search">Ad (içerir), üye kodu (içerir) ya da TAM 11 haneli TC (hash ile eşleşir).</param>
/// <param name="RoleId">Yalnızca bu role sahip kişiler.</param>
public sealed record ListUsersQuery(string? Search, Guid? RoleId, int Page, int PageSize);

public sealed class ListUsersValidator : AbstractValidator<ListUsersQuery>
{
    public const int MaxPageSize = 100;

    public ListUsersValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("Sayfa 1 veya daha büyük olmalı.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize).WithMessage($"Sayfa boyutu 1 ile {MaxPageSize} arasında olmalı.");
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
    }
}

public sealed class ListUsersHandler(KoopAppDbContext db, INationalIdProtector protector)
    : IQueryHandler<ListUsersQuery, PagedResult<UserListItem>>
{
    public async Task<PagedResult<UserListItem>> HandleAsync(ListUsersQuery query, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            if (term.Length == 11 && term.All(char.IsAsciiDigit))
            {
                // Tam TC: yalnızca arama hash'iyle eşleşir (TC hiçbir yerde açık aranmaz/saklanmaz).
                var hash = protector.ComputeLookupHash(term);
                users = users.Where(u => u.NationalIdHash == hash);
            }
            else
            {
                // LIKE joker karakterleri (% _ \) kullanıcı girdisi olarak etkisizleştirilir.
                var pattern = $"%{term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
                users = users.Where(u => EF.Functions.ILike(u.FullName, pattern)
                                         || db.Members.Any(m => m.UserId == u.Id && EF.Functions.ILike(m.MemberCode, pattern)));
            }
        }

        if (query.RoleId is { } roleId)
        {
            users = users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == roleId));
        }

        var total = await users.CountAsync(cancellationToken);
        var ids = await users.OrderBy(u => u.FullName).ThenBy(u => u.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

        var items = await UserListMapping.BuildAsync(db, protector, ids, cancellationToken);
        return new PagedResult<UserListItem>(items, query.Page, query.PageSize, total);
    }
}
