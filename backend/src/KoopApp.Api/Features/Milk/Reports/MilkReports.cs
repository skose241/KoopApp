using System.Globalization;
using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Milk.Records;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Domain.Milk;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Reports;

/// <summary>"yyyy-MM" ay metni (örn. 2026-11).</summary>
internal static class MilkMonth
{
    public static bool TryParse(string? text, out DateOnly firstDay)
    {
        firstDay = default;
        if (string.IsNullOrWhiteSpace(text) || !DateTime.TryParseExact(text.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            || parsed.Year is < 2000 or > 2100)
        {
            return false;
        }

        firstDay = new DateOnly(parsed.Year, parsed.Month, 1);
        return true;
    }

    public static DateOnly LastDay(DateOnly firstDay) => firstDay.AddMonths(1).AddDays(-1);
}

/// <param name="UnitPrice">O günün fiyatı; tanımlı değilse null.</param>
/// <param name="GrossAmount">BİLGİ AMAÇLI günlük brüt tutar (kuruşa yuvarlı); resmi tutar aylıktır. Fiyat yoksa null.</param>
public sealed record MilkDailyRow(
    DateOnly Date, decimal MorningKg, decimal EveningKg, decimal TotalKg, int MemberCount, decimal? UnitPrice, decimal? GrossAmount, bool PriceDefined);

/// <param name="MemberId">null = tüm üyelerin toplamı.</param>
public sealed record MilkDailyDto(DateOnly From, DateOnly To, Guid? MemberId, decimal TotalKg, IReadOnlyList<MilkDailyRow> Days);

public sealed record MilkPricePeriodDto(DateOnly PriceEffectiveFrom, decimal UnitPrice, decimal Kg, decimal GrossAmount, DateOnly FirstDay, DateOnly LastDay);

/// <param name="GrossEarnings">Resmi aylık brüt kazanç: fiyat dönemlerine göre gruplanmış (kg x fiyat) tutarlarının her biri kuruşa yuvarlanıp toplanır. Fiyatsız günlerin sütü dahil DEĞİLDİR.</param>
/// <param name="Warning">Fiyatsız gün varsa Türkçe uyarı metni; yoksa null.</param>
public sealed record MilkMonthlyDto(
    string Month,
    Guid MemberId,
    decimal TotalKg,
    decimal GrossEarnings,
    decimal PricedKg,
    decimal UnpricedKg,
    bool HasUnpricedMilk,
    string? Warning,
    IReadOnlyList<MilkPricePeriodDto> PricePeriods,
    IReadOnlyList<DateOnly> UnpricedDates,
    IReadOnlyList<MilkDailyRow> Days);

internal static class MilkReportMapping
{
    public const string UnpricedWarning = "Bu ayın bazı günlerinde süt fiyatı tanımlı değil; o günlerin sütü brüt kazanca dahil edilmedi.";

    public static MilkMonthlyDto ToMonthly(DateOnly month, Guid memberId, MonthlyEarning e, IReadOnlyList<MilkDailyRow> days) => new(
        $"{month:yyyy-MM}", memberId, e.TotalKg, e.GrossAmount, e.PricedKg, e.UnpricedKg, e.HasUnpricedMilk,
        e.HasUnpricedMilk ? UnpricedWarning : null,
        e.Periods.Select(p => new MilkPricePeriodDto(p.PriceEffectiveFrom, p.UnitPrice, p.Kg, p.Amount, p.FirstDay, p.LastDay)).ToList(),
        e.UnpricedDates, days);
}

/// <summary>Günlük toplamları (vardiya kırılımıyla) veritabanında gruplayıp getirir; fiyat ve tutar uygulama tarafında hesaplanır.</summary>
internal static class MilkDailyReader
{
    public static async Task<IReadOnlyList<MilkDailyRow>> ReadAsync(
        KoopAppDbContext db, DateOnly from, DateOnly to, Guid? memberId, IReadOnlyList<MilkPrice> prices, CancellationToken ct)
    {
        var records = MilkRecordQueries.Active(db).Where(r => r.Date >= from && r.Date <= to);
        if (memberId is { } id)
        {
            records = records.Where(r => r.MemberId == id);
        }

        var grouped = await records.GroupBy(r => r.Date)
            .Select(g => new
            {
                Date = g.Key,
                Morning = g.Sum(r => r.Shift == MilkShift.Morning ? r.QuantityKg : 0m),
                Evening = g.Sum(r => r.Shift == MilkShift.Evening ? r.QuantityKg : 0m),
                Members = g.Select(r => r.MemberId).Distinct().Count(),
            })
            .OrderBy(g => g.Date)
            .ToListAsync(ct);

        var earnings = MilkEarningsCalculator.Daily(grouped.Select(g => new DailyMilk(g.Date, g.Morning + g.Evening)), prices)
            .ToDictionary(e => e.Date);
        return grouped.Select(g =>
        {
            var e = earnings[g.Date];
            return new MilkDailyRow(g.Date, g.Morning, g.Evening, g.Morning + g.Evening, g.Members, e.UnitPrice, e.Amount, e.HasPrice);
        }).ToList();
    }
}

// ---------- Günlük ----------

public sealed record GetMilkDailyQuery(DateOnly From, DateOnly To, Guid? MemberId);

public sealed class GetMilkDailyValidator : AbstractValidator<GetMilkDailyQuery>
{
    public const int MaxRangeDays = 366;

    public GetMilkDailyValidator()
    {
        RuleFor(x => x.From).ValidPriceDate();
        RuleFor(x => x.To).ValidPriceDate();
        RuleFor(x => x).Must(x => x.To >= x.From).WithMessage("Bitiş tarihi başlangıçtan önce olamaz.")
            .Must(x => x.To.DayNumber - x.From.DayNumber < MaxRangeDays).WithMessage($"Tarih aralığı en fazla {MaxRangeDays} gün olabilir.");
    }
}

internal sealed class GetMilkDailyHandler(KoopAppDbContext db) : IQueryHandler<GetMilkDailyQuery, Outcome<MilkDailyDto>>
{
    public async Task<Outcome<MilkDailyDto>> HandleAsync(GetMilkDailyQuery query, CancellationToken cancellationToken)
    {
        if (query.MemberId is { } id && !await db.Members.AnyAsync(m => m.Id == id, cancellationToken))
        {
            return Outcome<MilkDailyDto>.Fail(ApiFailure.NotFound("Üye bulunamadı."));
        }

        var prices = await MilkPrices.LoadAsync(db, cancellationToken);
        var days = await MilkDailyReader.ReadAsync(db, query.From, query.To, query.MemberId, prices, cancellationToken);
        return Outcome<MilkDailyDto>.Ok(new MilkDailyDto(query.From, query.To, query.MemberId, days.Sum(d => d.TotalKg), days));
    }
}

// ---------- Aylık (tek üye) ----------

public sealed record GetMilkMonthlyQuery(string Month, Guid MemberId);

public sealed class GetMilkMonthlyValidator : AbstractValidator<GetMilkMonthlyQuery>
{
    public GetMilkMonthlyValidator()
    {
        RuleFor(x => x.Month).Must(m => MilkMonth.TryParse(m, out _)).WithMessage("Ay yyyy-MM biçiminde olmalı (ör. 2026-11).");
    }
}

internal sealed class GetMilkMonthlyHandler(KoopAppDbContext db) : IQueryHandler<GetMilkMonthlyQuery, Outcome<MilkMonthlyDto>>
{
    public async Task<Outcome<MilkMonthlyDto>> HandleAsync(GetMilkMonthlyQuery query, CancellationToken cancellationToken)
    {
        if (!await db.Members.AnyAsync(m => m.Id == query.MemberId, cancellationToken))
        {
            return Outcome<MilkMonthlyDto>.Fail(ApiFailure.NotFound("Üye bulunamadı."));
        }

        MilkMonth.TryParse(query.Month, out var first); // doğrulayıcı geçerliliği denetledi
        var prices = await MilkPrices.LoadAsync(db, cancellationToken);
        var days = await MilkDailyReader.ReadAsync(db, first, MilkMonth.LastDay(first), query.MemberId, prices, cancellationToken);
        var earning = MilkEarningsCalculator.Monthly(first, days.Select(d => new DailyMilk(d.Date, d.TotalKg)), prices);
        return Outcome<MilkMonthlyDto>.Ok(MilkReportMapping.ToMonthly(first, query.MemberId, earning, days));
    }
}

// ---------- Aylık (tüm üyeler) ----------

public sealed record GetMilkMonthlyTotalsQuery(string Month);

public sealed class GetMilkMonthlyTotalsValidator : AbstractValidator<GetMilkMonthlyTotalsQuery>
{
    public GetMilkMonthlyTotalsValidator()
    {
        RuleFor(x => x.Month).Must(m => MilkMonth.TryParse(m, out _)).WithMessage("Ay yyyy-MM biçiminde olmalı (ör. 2026-11).");
    }
}

public sealed record MilkMonthlyMemberRow(Guid MemberId, string MemberCode, string FullName, decimal TotalKg, decimal GrossEarnings, bool HasUnpricedMilk);

/// <param name="GrossEarnings">Üyelerin RESMİ aylık brütlerinin toplamı (her üye kendi içinde yuvarlanır, sonra toplanır; ödenecek tutarlarla tutarlı olsun diye).</param>
public sealed record MilkMonthlyTotalsDto(
    string Month, decimal TotalKg, decimal GrossEarnings, bool HasUnpricedMilk, IReadOnlyList<MilkMonthlyMemberRow> Members);

internal sealed class GetMilkMonthlyTotalsHandler(KoopAppDbContext db) : IQueryHandler<GetMilkMonthlyTotalsQuery, MilkMonthlyTotalsDto>
{
    public async Task<MilkMonthlyTotalsDto> HandleAsync(GetMilkMonthlyTotalsQuery query, CancellationToken cancellationToken)
    {
        MilkMonth.TryParse(query.Month, out var first);
        var last = MilkMonth.LastDay(first);
        var prices = await MilkPrices.LoadAsync(db, cancellationToken);

        var perMemberDay = await MilkRecordQueries.Active(db).Where(r => r.Date >= first && r.Date <= last)
            .GroupBy(r => new { r.MemberId, r.Date })
            .Select(g => new { g.Key.MemberId, g.Key.Date, Kg = g.Sum(r => r.QuantityKg) })
            .ToListAsync(cancellationToken);

        var memberIds = perMemberDay.Select(x => x.MemberId).Distinct().ToList();
        var members = await db.Members.AsNoTracking().Where(m => memberIds.Contains(m.Id))
            .Select(m => new { m.Id, m.MemberCode, m.FullName }).ToDictionaryAsync(m => m.Id, cancellationToken);

        var rows = perMemberDay.GroupBy(x => x.MemberId)
            .Select(g =>
            {
                var e = MilkEarningsCalculator.Monthly(first, g.Select(x => new DailyMilk(x.Date, x.Kg)), prices);
                var m = members[g.Key];
                return new MilkMonthlyMemberRow(g.Key, m.MemberCode, m.FullName, e.TotalKg, e.GrossAmount, e.HasUnpricedMilk);
            })
            .OrderBy(r => r.MemberCode)
            .ToList();

        return new MilkMonthlyTotalsDto($"{first:yyyy-MM}", rows.Sum(r => r.TotalKg), rows.Sum(r => r.GrossEarnings), rows.Any(r => r.HasUnpricedMilk), rows);
    }
}
