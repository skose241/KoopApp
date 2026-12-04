using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Pricing.Prices;

internal static class PriceMapping
{
    /// <summary>
    /// <paramref name="activeStarts"/>: aynı ürünün iptal edilmemiş fiyat başlangıçları (sıralı); bitiş tarihi (ValidUntil) buradan türetilir.
    /// </summary>
    public static PriceDto ToDto(Price p, IReadOnlyList<DateOnly> activeStarts, bool details)
    {
        DateOnly? validUntil = null;
        if (!p.IsCancelled)
        {
            var next = activeStarts.Where(d => d > p.EffectiveFrom).Select(d => (DateOnly?)d).FirstOrDefault();
            validUntil = next?.AddDays(-1);
        }

        return new PriceDto(p.Id, p.ProductId, p.EffectiveFrom, validUntil, p.UnitPrice, p.Source, p.IsCancelled, p.CancelledAtUtc,
            details ? p.CancelReason : null, details ? p.CreatedByUserId : null, details ? p.CancelledByUserId : null, p.CreatedAtUtc);
    }
}

// ---------- Fiyat ekle ----------

/// <summary>İleri tarihli fiyat serbesttir (ay sonunda gelecek ayın fiyatı duyurulabilir). Aynı ürün + tarih için ikinci geçerli fiyat girilemez.</summary>
public sealed record AddPriceCommand(Guid ProductId, DateOnly EffectiveFrom, decimal UnitPrice);

public sealed class AddPriceValidator : AbstractValidator<AddPriceCommand>
{
    public AddPriceValidator()
    {
        RuleFor(x => x.EffectiveFrom).ValidPriceDate();
        RuleFor(x => x.UnitPrice).ValidUnitPrice();
    }
}

internal sealed class AddPriceHandler(KoopAppDbContext db, ICurrentUser user, TimeProvider time)
    : ICommandHandler<AddPriceCommand, Outcome<PriceDto>>
{
    public async Task<Outcome<PriceDto>> HandleAsync(AddPriceCommand command, CancellationToken cancellationToken)
    {
        if (!await db.Products.AnyAsync(p => p.Id == command.ProductId, cancellationToken))
        {
            return Outcome<PriceDto>.Fail(ApiFailure.NotFound("Ürün bulunamadı."));
        }

        if (await db.Prices.AnyAsync(p => p.ProductId == command.ProductId && p.EffectiveFrom == command.EffectiveFrom && p.CancelledAtUtc == null, cancellationToken))
        {
            return Outcome<PriceDto>.Fail(Exists());
        }

        var price = new Price
        {
            ProductId = command.ProductId,
            EffectiveFrom = command.EffectiveFrom,
            UnitPrice = command.UnitPrice,
            Source = "Manual",
            CreatedByUserId = user.UserId,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
        };
        db.Prices.Add(price);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Outcome<PriceDto>.Fail(Exists());
        }

        var starts = await ActiveStartsAsync(db, command.ProductId, cancellationToken);
        return Outcome<PriceDto>.Ok(PriceMapping.ToDto(price, starts, details: true));
    }

    internal static async Task<IReadOnlyList<DateOnly>> ActiveStartsAsync(KoopAppDbContext db, Guid productId, CancellationToken ct)
        => await db.Prices.AsNoTracking().Where(p => p.ProductId == productId && p.CancelledAtUtc == null)
            .OrderBy(p => p.EffectiveFrom).Select(p => p.EffectiveFrom).ToListAsync(ct);

    private static ApiFailure Exists() => ApiFailure.Conflict(
        "Bu ürün için bu başlangıç tarihli geçerli bir fiyat zaten var. Fiyat üzerine yazılmaz; yanlışsa önce iptal edin.", ApiErrorCodes.PriceExists);
}

// ---------- Fiyat iptal ----------

public sealed record CancelPriceCommand(Guid PriceId, string Reason);

public sealed class CancelPriceValidator : AbstractValidator<CancelPriceCommand>
{
    public CancelPriceValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().WithMessage("İptal gerekçesi zorunlu.")
            .Must(r => r.Trim().Length >= 3).WithMessage("İptal gerekçesi en az 3 karakter olmalı.")
            .MaximumLength(500).WithMessage("İptal gerekçesi en fazla 500 karakter olabilir.");
    }
}

/// <summary>
/// Yanlış girilen fiyatı gerekçeyle iptal eder: satır silinmez, hesaplarda kullanılmaz, geçmişte "iptal" görünür.
/// Audit'e (Updated) iptal alanları yazılır.
/// </summary>
// Faz 3 notu: kilitli bir hakediş ayını etkileyen fiyatın iptali burada engellenecek (belge §1). Tek kontrol noktası burasıdır.
internal sealed class CancelPriceHandler(KoopAppDbContext db, ICurrentUser user, TimeProvider time)
    : ICommandHandler<CancelPriceCommand, Outcome<PriceDto>>
{
    public async Task<Outcome<PriceDto>> HandleAsync(CancelPriceCommand command, CancellationToken cancellationToken)
    {
        var price = await db.Prices.SingleOrDefaultAsync(p => p.Id == command.PriceId, cancellationToken);
        if (price is null)
        {
            return Outcome<PriceDto>.Fail(ApiFailure.NotFound("Fiyat bulunamadı."));
        }

        if (price.IsCancelled)
        {
            return Outcome<PriceDto>.Fail(ApiFailure.Conflict("Bu fiyat zaten iptal edilmiş.", ApiErrorCodes.PriceAlreadyCancelled));
        }

        price.CancelledAtUtc = time.GetUtcNow().UtcDateTime;
        price.CancelledByUserId = user.UserId ?? throw new InvalidOperationException("Kimliği doğrulanmış kullanıcı bekleniyordu.");
        price.CancelReason = command.Reason.Trim();
        await db.SaveChangesAsync(cancellationToken);

        var starts = await AddPriceHandler.ActiveStartsAsync(db, price.ProductId, cancellationToken);
        return Outcome<PriceDto>.Ok(PriceMapping.ToDto(price, starts, details: true));
    }
}

// ---------- Fiyat geçmişi (tablo) ----------

public sealed record ListProductPricesQuery(Guid ProductId, bool IncludeCancelled);

internal sealed class ListProductPricesHandler(KoopAppDbContext db, ICurrentUser user)
    : IQueryHandler<ListProductPricesQuery, Outcome<IReadOnlyList<PriceDto>>>
{
    public async Task<Outcome<IReadOnlyList<PriceDto>>> HandleAsync(ListProductPricesQuery query, CancellationToken cancellationToken)
    {
        if (!await db.Products.AnyAsync(p => p.Id == query.ProductId, cancellationToken))
        {
            return Outcome<IReadOnlyList<PriceDto>>.Fail(ApiFailure.NotFound("Ürün bulunamadı."));
        }

        var details = await PricingSupport.CanSeeDetailsAsync(user, cancellationToken);
        var prices = await db.Prices.AsNoTracking()
            .Where(p => p.ProductId == query.ProductId && (query.IncludeCancelled || p.CancelledAtUtc == null))
            .OrderByDescending(p => p.EffectiveFrom).ThenBy(p => p.CreatedAtUtc)
            .ToListAsync(cancellationToken);
        var starts = prices.Where(p => !p.IsCancelled).Select(p => p.EffectiveFrom).Order().ToList();

        return Outcome<IReadOnlyList<PriceDto>>.Ok(prices.Select(p => PriceMapping.ToDto(p, starts, details)).ToList());
    }
}

// ---------- Belirli tarihte geçerli fiyat ----------

/// <param name="Date">Verilmezse bugün (Türkiye).</param>
public sealed record GetPriceAtQuery(Guid ProductId, DateOnly? Date);

internal sealed class GetPriceAtHandler(KoopAppDbContext db, TimeProvider time)
    : IQueryHandler<GetPriceAtQuery, Outcome<PriceAtDto>>
{
    public async Task<Outcome<PriceAtDto>> HandleAsync(GetPriceAtQuery query, CancellationToken cancellationToken)
    {
        if (!await db.Products.AnyAsync(p => p.Id == query.ProductId, cancellationToken))
        {
            return Outcome<PriceAtDto>.Fail(ApiFailure.NotFound("Ürün bulunamadı."));
        }

        var date = query.Date ?? PricingSupport.Today(time);
        var price = await db.Prices.AsNoTracking()
            .Where(p => p.ProductId == query.ProductId && p.CancelledAtUtc == null && p.EffectiveFrom <= date)
            .OrderByDescending(p => p.EffectiveFrom)
            .Select(p => new { p.UnitPrice, p.EffectiveFrom })
            .FirstOrDefaultAsync(cancellationToken);

        return Outcome<PriceAtDto>.Ok(new PriceAtDto(date, price?.UnitPrice, price?.EffectiveFrom));
    }
}

// ---------- Grafik verisi ----------

public sealed record GetPriceHistoryQuery(Guid ProductId, DateOnly From, DateOnly To);

public sealed class GetPriceHistoryValidator : AbstractValidator<GetPriceHistoryQuery>
{
    public const int MaxDays = 3660;

    public GetPriceHistoryValidator()
    {
        RuleFor(x => x.From).ValidPriceDate();
        RuleFor(x => x.To).ValidPriceDate();
        RuleFor(x => x).Must(x => x.To >= x.From).WithMessage("Bitiş tarihi başlangıçtan önce olamaz.")
            .Must(x => x.To.DayNumber - x.From.DayNumber <= MaxDays).WithMessage("Tarih aralığı en fazla 10 yıl olabilir.");
    }
}

internal sealed class GetPriceHistoryHandler(KoopAppDbContext db)
    : IQueryHandler<GetPriceHistoryQuery, Outcome<PriceHistoryDto>>
{
    public async Task<Outcome<PriceHistoryDto>> HandleAsync(GetPriceHistoryQuery query, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking().Where(p => p.Id == query.ProductId)
            .Select(p => new { p.Name, p.Unit }).SingleOrDefaultAsync(cancellationToken);
        if (product is null)
        {
            return Outcome<PriceHistoryDto>.Fail(ApiFailure.NotFound("Ürün bulunamadı."));
        }

        var active = await db.Prices.AsNoTracking()
            .Where(p => p.ProductId == query.ProductId && p.CancelledAtUtc == null && p.EffectiveFrom <= query.To)
            .OrderBy(p => p.EffectiveFrom)
            .Select(p => new PriceHistoryPoint(p.EffectiveFrom, p.UnitPrice))
            .ToListAsync(cancellationToken);

        // Aralığın başında geçerli olan fiyat (From'dan önce başlamış en yeni) + aralık içinde başlayanlar.
        var carry = active.LastOrDefault(p => p.EffectiveFrom <= query.From);
        var points = active.Where(p => p.EffectiveFrom > query.From).ToList();
        if (carry is not null)
        {
            points.Insert(0, carry);
        }

        return Outcome<PriceHistoryDto>.Ok(new PriceHistoryDto(query.ProductId, product.Name, product.Unit, query.From, query.To, points));
    }
}
