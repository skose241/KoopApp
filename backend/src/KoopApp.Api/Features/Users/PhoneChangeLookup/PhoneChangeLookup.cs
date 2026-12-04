using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Users.PhoneChangeLookup;

/// <param name="Search">Ad (içerir), üye kodu (içerir) ya da TAM 11 haneli TC. Boşsa sonuç dönmez.</param>
public sealed record PhoneChangeLookupQuery(string? Search);

/// <summary>Dar sonuç: telefon, rol, öneri ve diğer hesap ayrıntıları YOKTUR.</summary>
public sealed record PhoneChangeLookupItem(Guid UserId, string FullName, string? NationalIdMasked, string? MemberCode, bool AccountActivated, bool IsActive);

public sealed class PhoneChangeLookupValidator : AbstractValidator<PhoneChangeLookupQuery>
{
    public PhoneChangeLookupValidator() => RuleFor(x => x.Search).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
}

// KARAR: pasif hesaplar da listelenir (IsActive alanıyla işaretli): pasif kişinin telefonu yeniden aktifleştirmeden önce düzeltilebilmeli;
// gizlemek "kayıt yok" ile karışırdı.
public sealed class PhoneChangeLookupHandler(KoopAppDbContext db, INationalIdProtector protector)
    : IQueryHandler<PhoneChangeLookupQuery, IReadOnlyList<PhoneChangeLookupItem>>
{
    public const int MaxResults = 20;

    public async Task<IReadOnlyList<PhoneChangeLookupItem>> HandleAsync(PhoneChangeLookupQuery query, CancellationToken cancellationToken)
    {
        var term = query.Search?.Trim();
        if (string.IsNullOrEmpty(term))
        {
            return []; // tüm listeyi dökmesin
        }

        var users = db.Users.AsNoTracking();
        if (term.Length == 11 && term.All(char.IsAsciiDigit))
        {
            var hash = protector.ComputeLookupHash(term);
            users = users.Where(u => u.NationalIdHash == hash);
        }
        else
        {
            var pattern = $"%{term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            users = users.Where(u => EF.Functions.ILike(u.FullName, pattern)
                                     || db.Members.Any(m => m.UserId == u.Id && EF.Functions.ILike(m.MemberCode, pattern)));
        }

        var rows = await users.OrderBy(u => u.FullName).ThenBy(u => u.Id).Take(MaxResults)
            .Select(u => new
            {
                u.Id, u.FullName, u.NationalIdEncrypted, u.AccountStatus, u.IsActive,
                MemberCode = db.Members.Where(m => m.UserId == u.Id).Select(m => m.MemberCode).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new PhoneChangeLookupItem(
            r.Id, r.FullName,
            r.NationalIdEncrypted is null ? null : protector.Mask(protector.Decrypt(r.NationalIdEncrypted)),
            r.MemberCode, r.AccountStatus != Identity.AccountStatus.PendingActivation, r.IsActive)).ToList();
    }
}
