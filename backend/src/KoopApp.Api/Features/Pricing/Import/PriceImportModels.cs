using System.Text.Json.Serialization;

namespace KoopApp.Api.Features.Pricing.Import;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PriceImportRowStatus
{
    /// <summary>Yeni fiyat satırı eklenecek/eklendi.</summary>
    Create,

    /// <summary>Aynı ürün + başlangıç tarihi + aynı fiyat zaten var (ya da dosyada daha önce geçti); atlanır.</summary>
    Unchanged,

    /// <summary>Satırda hata var; hata olan bir dosyada hiçbir satır yazılmaz.</summary>
    Error,
}

/// <param name="RowNumber">Excel'deki satır numarası (1 tabanlı). Geçmiş tablosunda bir satırdan birden çok fiyat (ay sütunları) çıkar; hepsi aynı satır numarasını taşır.</param>
/// <param name="Section">"Current" (Güncel fiyat tablosu) ya da "History" (aylık fiyat değişim tablosu).</param>
/// <param name="NewProduct">Ürün sistemde yok: içe aktarmayla yeni ürün oluşturulacak ("yeni ürün oluşturulacak" uyarısı).</param>
/// <param name="NewSupplier">Firma sistemde yok: yeni firma oluşturulacak.</param>
public sealed record PriceImportRowResult(
    int RowNumber,
    string Section,
    string? ProductName,
    string? ProductCode,
    DateOnly? EffectiveFrom,
    decimal? UnitPrice,
    PriceImportRowStatus Status,
    bool NewProduct,
    bool NewSupplier,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <param name="NewProducts">Oluşturulacak yeni ürün sayısı (tekil).</param>
/// <param name="NewSuppliers">Oluşturulacak yeni firma sayısı (tekil).</param>
public sealed record PriceImportSummary(int TotalRows, int Create, int Unchanged, int Error, int NewProducts, int NewSuppliers, int WarningCount);

/// <param name="Applied">Gerçekten yazıldı mı? Önizlemede her zaman false; içe aktarmada yalnızca hiç hata yoksa true.</param>
public sealed record PriceImportReport(bool Applied, PriceImportSummary Summary, IReadOnlyList<PriceImportRowResult> Rows);

/// <summary>Okunmuş, henüz doğrulanmamış "güncel fiyat" tablosu satırı (hücreler metin).</summary>
internal sealed record RawCurrentPriceRow(int RowNumber, string Name, string Unit, string Price, string Firm, string Start, string Category, string Code);

/// <summary>Geçmiş (matris) tablosu satırı: etiket + her ay sütunu için (ayın ilk günü, fiyat metni). Boş hücreler okunmaz.</summary>
internal sealed record RawHistoryRow(int RowNumber, string Label, IReadOnlyList<(DateOnly Date, string Price)> Cells);

internal sealed record RawPriceSheet(IReadOnlyList<RawCurrentPriceRow> Current, IReadOnlyList<RawHistoryRow> History);

public sealed class PriceImportOptions
{
    public const int MaxRows = 2000;
}
