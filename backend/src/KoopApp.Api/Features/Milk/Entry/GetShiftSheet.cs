using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Domain.Milk;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Entry;

public sealed record GetShiftSheetQuery(DateOnly Date, MilkShift Shift);

public sealed record ShiftSheetRecord(Guid Id, decimal QuantityKg, string? Note, bool CanEdit);

/// <param name="Record">O üye için o gün/vardiyada zaten kayıt varsa dolu (tabloda dolu gösterilir; yeniden kayıt açılmaz).</param>
public sealed record ShiftSheetRow(Guid MemberId, string MemberCode, string FullName, ShiftSheetRecord? Record);

/// <param name="CanEnter">İsteği yapan kişi bu tarihe kayıt girebilir mi (Çalışan: bugün/dün; Muhasebe: geçmişin tamamı). false ise tablo yalnızca okunur.</param>
public sealed record ShiftSheetDto(DateOnly Date, MilkShift Shift, bool CanEnter, IReadOnlyList<ShiftSheetRow> Rows);

public sealed class GetShiftSheetValidator : AbstractValidator<GetShiftSheetQuery>
{
    public GetShiftSheetValidator()
    {
        RuleFor(x => x.Shift).IsInEnum().WithMessage("Vardiya geçersiz.");
        RuleFor(x => x.Date).ValidPriceDate();
    }
}

/// <summary>
/// Vardiya tablosu: yalnızca AKTİF üyeler, ad ve üye kodu (TC/telefon yok) + varsa o gün/vardiyadaki mevcut kayıt.
/// </summary>
internal sealed class GetShiftSheetHandler(KoopAppDbContext db, ICurrentUser user, TimeProvider time)
    : IQueryHandler<GetShiftSheetQuery, Outcome<ShiftSheetDto>>
{
    public async Task<Outcome<ShiftSheetDto>> HandleAsync(GetShiftSheetQuery query, CancellationToken cancellationToken)
    {
        var entry = await MilkEntryAccess.ResolveAsync(user, cancellationToken);
        if (!entry.CanCreate)
        {
            return Outcome<ShiftSheetDto>.Fail(ApiFailure.Forbidden("Süt kaydı girme yetkiniz yok.", MilkErrorCodes.Forbidden));
        }

        var today = TurkeyTime.Today(time);
        if (query.Date > today)
        {
            return Outcome<ShiftSheetDto>.Fail(ApiFailure.BadRequest("Gelecek tarihe süt kaydı girilemez.", MilkErrorCodes.DateInFuture));
        }

        var members = await db.Members.AsNoTracking().Where(m => m.IsActive)
            .OrderBy(m => m.MemberCode).Select(m => new { m.Id, m.MemberCode, m.FullName }).ToListAsync(cancellationToken);
        var existing = (await db.MilkRecords.AsNoTracking()
                .Where(r => r.DeletedAtUtc == null && r.Date == query.Date && r.Shift == query.Shift)
                .ToListAsync(cancellationToken))
            .ToDictionary(r => r.MemberId);

        var access = await MilkEditAccess.ResolveAsync(user, time, cancellationToken);
        var rows = members.Select(m => new ShiftSheetRow(m.Id, m.MemberCode, m.FullName,
            existing.TryGetValue(m.Id, out var r)
                ? new ShiftSheetRecord(r.Id, r.QuantityKg, r.Note, access.CanEdit(r.EnteredByUserId, r.CreatedAtUtc))
                : null)).ToList();

        var canEnter = MilkRules.CheckEntryDate(query.Date, today, entry.CanBackdate) == EntryDateCheck.Allowed;
        return Outcome<ShiftSheetDto>.Ok(new ShiftSheetDto(query.Date, query.Shift, canEnter, rows));
    }
}
