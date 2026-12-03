using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Members.ListMembers;

public sealed record ListMembersQuery(MemberView View, string? Search, int Page, int PageSize);

public sealed class ListMembersValidator : AbstractValidator<ListMembersQuery>
{
    public const int MaxPageSize = 100;

    public ListMembersValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("Sayfa 1 veya daha büyük olmalı.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize).WithMessage($"Sayfa boyutu 1 ile {MaxPageSize} arasında olmalı.");
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
    }
}

public sealed class ListMembersHandler(KoopAppDbContext db, INationalIdProtector protector)
    : IQueryHandler<ListMembersQuery, PagedResult<MemberDto>>
{
    public async Task<PagedResult<MemberDto>> HandleAsync(ListMembersQuery query, CancellationToken cancellationToken)
    {
        var members = db.Members.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // LIKE joker karakterleri (% _ \) kullanıcı girdisi olarak etkisizleştirilir.
            var escaped = query.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var pattern = $"%{escaped}%";
            members = members.Where(m => EF.Functions.ILike(m.FullName, pattern) || EF.Functions.ILike(m.MemberCode, pattern));
        }

        var total = await members.CountAsync(cancellationToken);
        var page = await members
            .OrderBy(m => m.MemberCode)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(m => new { Member = m, m.User!.AccountStatus, m.User.NationalIdEncrypted })
            .ToListAsync(cancellationToken);

        var items = page.Select(x => MemberMapping.ToDto(x.Member, x.AccountStatus, x.NationalIdEncrypted, query.View, protector)).ToList();
        return new PagedResult<MemberDto>(items, query.Page, query.PageSize, total);
    }
}
