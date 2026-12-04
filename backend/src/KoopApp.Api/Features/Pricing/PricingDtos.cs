namespace KoopApp.Api.Features.Pricing;

public sealed record SupplierDto(Guid Id, string Name, DateOnly? ContractStart, DateOnly? ContractEnd, string? Note);

/// <param name="CurrentUnitPrice">Bugün (Türkiye) geçerli fiyat; hiç fiyat tanımlı değilse null.</param>
public sealed record ProductDto(
    Guid Id,
    string Code,
    string Name,
    ProductCategory Category,
    ProductUnit Unit,
    Guid? SupplierId,
    string? SupplierName,
    bool IsActive,
    decimal? CurrentUnitPrice,
    DateOnly? CurrentPriceEffectiveFrom);

/// <param name="ValidUntil">Bir sonraki (iptal edilmemiş) fiyatın başlangıcından bir gün önce; son fiyatsa ya da iptal edilmişse null.</param>
/// <param name="CancelReason">Yalnızca fiyat girme izni olanlara (Muhasebe) gelir; diğerlerinde null.</param>
/// <param name="CreatedByUserId">Yalnızca fiyat girme izni olanlara gelir; diğerlerinde null.</param>
/// <param name="CancelledByUserId">Yalnızca fiyat girme izni olanlara gelir; diğerlerinde null.</param>
public sealed record PriceDto(
    Guid Id,
    Guid ProductId,
    DateOnly EffectiveFrom,
    DateOnly? ValidUntil,
    decimal UnitPrice,
    string Source,
    bool IsCancelled,
    DateTime? CancelledAtUtc,
    string? CancelReason,
    Guid? CreatedByUserId,
    Guid? CancelledByUserId,
    DateTime CreatedAtUtc);

/// <param name="UnitPrice">O tarihte geçerli fiyat; tanımlı fiyat yoksa null ("fiyat tanımlı değil").</param>
public sealed record PriceAtDto(DateOnly Date, decimal? UnitPrice, DateOnly? EffectiveFrom);

public sealed record PriceHistoryPoint(DateOnly EffectiveFrom, decimal UnitPrice);

/// <summary>
/// Grafik verisi. İlk nokta, aralığın BAŞINDA geçerli olan fiyattır (kendi gerçek başlangıç tarihiyle, yani From'dan önce olabilir);
/// ardından aralık içinde başlayan fiyatlar gelir. İptal edilmiş fiyatlar yer almaz.
/// </summary>
public sealed record PriceHistoryDto(
    Guid ProductId, string ProductName, ProductUnit Unit, DateOnly From, DateOnly To, IReadOnlyList<PriceHistoryPoint> Points);
