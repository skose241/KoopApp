using System.Text.Json.Serialization;
using KoopApp.Api.Infrastructure.Auditing;

namespace KoopApp.Api.Features.Pricing;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProductCategory
{
    Milk,
    Feed,
    Fertilizer,
    Medicine,
    Water,
    Machine,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProductUnit
{
    Kg,
    Bag,
    Piece,
    Hour,
}

/// <summary>Kategori -> birim eşlemesi (CLAUDE.md "Verilen Hizmetlerdeki Tanımlamalar"): süt kg, yem/gübre çuval, ilaç adet, su/makine saat.</summary>
public static class ProductRules
{
    public static ProductUnit UnitOf(ProductCategory category) => category switch
    {
        ProductCategory.Milk => ProductUnit.Kg,
        ProductCategory.Feed or ProductCategory.Fertilizer => ProductUnit.Bag,
        ProductCategory.Medicine => ProductUnit.Piece,
        ProductCategory.Water or ProductCategory.Machine => ProductUnit.Hour,
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    /// <summary>Fiyat için üst sınır (yanlış sıfır/virgül yazımını yakalamak için); birim fiyat numeric(18,4).</summary>
    public const decimal MaxUnitPrice = 1_000_000m;

    public const int MaxUnitPriceDecimals = 4;
}

/// <summary>Sistemdeki sabit kimlikler. Süt, sistemde tek ve sabit bir üründür (belge §1); migration seed'i bu kimlikle yazar.</summary>
public static class WellKnownProducts
{
    public static readonly Guid MilkId = new("018f0000-0000-7000-8000-000000000001");
    public const string MilkCode = "SUT";
    public const string MilkName = "Süt";
}

/// <summary>Sözleşmeli firma ve sözleşme bilgisi (ad, başlangıç–bitiş, not). Prototipte yalnızca bilgi amaçlıdır; fiyat hesabını etkilemez.</summary>
public class Supplier : IAuditable
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public DateOnly? ContractStart { get; set; }
    public DateOnly? ContractEnd { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAtUtc { get; init; } = TimeProvider.System.GetUtcNow().UtcDateTime;

    // Sözleşme bilgisi ticari olarak hassastır: Admin görmesin diye Financial.
    public AuditCategory AuditCategory => AuditCategory.Financial;
}

/// <summary>Fiyatlanan kalem. Fiyat hizmet türüne değil ürüne bağlıdır (iki yem türü = iki ürün).</summary>
public class Product : IAuditable
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ProductCategory Category { get; init; }
    public ProductUnit Unit { get; init; }
    public Guid? SupplierId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; init; } = TimeProvider.System.GetUtcNow().UtcDateTime;

    public AuditCategory AuditCategory => AuditCategory.Financial;
}

/// <summary>
/// Tarihli birim fiyat. ASLA üzerine yazılmaz: yeni fiyat yeni satırdır; yanlış fiyat gerekçeyle İPTAL edilir (satır silinmez).
/// Bir fiyat, sonraki (iptal edilmemiş) fiyatın başlangıcına kadar geçerlidir.
/// </summary>
public class Price : IAuditable
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid ProductId { get; init; }
    public DateOnly EffectiveFrom { get; init; }

    /// <summary>numeric(18,4): kuruşun altı da tutulabilir (18,7550 TL/kg); tutarlar kuruşa yuvarlanır.</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>"Manual" ya da "Excel".</summary>
    public string Source { get; init; } = "Manual";

    public Guid? CreatedByUserId { get; init; }
    public DateTime CreatedAtUtc { get; init; } = TimeProvider.System.GetUtcNow().UtcDateTime;

    // İptal bilgisi: üçü birlikte dolar (veritabanı kısıtı).
    public DateTime? CancelledAtUtc { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public string? CancelReason { get; set; }

    public bool IsCancelled => CancelledAtUtc is not null;

    public AuditCategory AuditCategory => AuditCategory.Financial;
}
