using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Records;

public sealed record ListMilkRecordsQuery(DateOnly From, DateOnly To, Guid? MemberId, MilkShift? Shift, int Page, int PageSize);

/// <param name="TotalKg">Filtreye uyan TÜM kayıtların (yalnızca bu sayfanın değil) toplam kg'ı.</param>
public sealed record MilkRecordPage(IReadOnlyList<MilkRecordDto> Items, int Page, int PageSize, int TotalCount, decimal TotalKg);

public sealed class ListMilkRecordsValidator : AbstractValidator<ListMilkRecordsQuery>
{
    public const int MaxPageSize = 200;
    public const int MaxRangeDays = 366;

    public ListMilkRecordsValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("Sayfa 1 veya daha büyük olmalı.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize).WithMessage($"Sayfa boyutu 1 ile {MaxPageSize} arasında olmalı.");
        RuleFor(x => x).Must(x => x.To >= x.From).WithMessage("Bitiş tarihi başlangıçtan önce olamaz.")
            .Must(x => x.To.DayNumber - x.From.DayNumber < MaxRangeDays).WithMessage($"Tarih aralığı en fazla {MaxRangeDays} gün olabilir.");
        RuleFor(x => x.Shift).IsInEnum().When(x => x.Shift is not null).WithMessage("Vardiya geçersiz.");
    }
}

internal sealed class ListMilkRecordsHandler(KoopAppDbContext db, ICurrentUser user, TimeProvider time)
    : IQueryHandler<ListMilkRecordsQuery, MilkRecordPage>
{
    public async Task<MilkRecordPage> HandleAsync(ListMilkRecordsQuery query, CancellationToken cancellationToken)
    {
        var records = MilkRecordQueries.Active(db).Where(r => r.Date >= query.From && r.Date <= query.To);
        if (query.MemberId is { } memberId)
        {
            records = records.Where(r => r.MemberId == memberId);
        }

        if (query.Shift is { } shift)
        {
            records = records.Where(r => r.Shift == shift);
        }

        var total = await records.CountAsync(cancellationToken);
        var totalKg = await records.SumAsync(r => (decimal?)r.QuantityKg, cancellationToken) ?? 0m;

        // En yeni gün üstte; aynı günde Akşam önce (vardiya metin olarak saklandığı için alfabetik: Evening < Morning), sonra üye koduna göre.
        var rows = await MilkRecordQueries.ProjectOrdered(db, records)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var access = await MilkEditAccess.ResolveAsync(user, time, cancellationToken);
        return new MilkRecordPage(rows.Select(r => r.ToDto(access)).ToList(), query.Page, query.PageSize, total, totalKg);
    }
}
