using System.Text.Json.Serialization;

namespace KoopApp.Api.Features.Milk.Import;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MilkImportRowStatus
{
    /// <summary>Yeni süt kaydı yazılacak/yazıldı.</summary>
    Create,

    /// <summary>Aynı üye + tarih + vardiya için AYNI miktar zaten kayıtlı (ya da dosyada daha önce geçti); atlanır.</summary>
    Unchanged,

    /// <summary>Satırda hata var; hata olan bir dosyada hiçbir satır yazılmaz.</summary>
    Error,
}

/// <param name="RowNumber">Excel'deki satır numarası (1 tabanlı).</param>
/// <param name="MemberCode">Okunabildiyse üye kodu. Ad/TC/telefon rapora KONMAZ.</param>
public sealed record MilkImportRowResult(
    int RowNumber,
    string? MemberCode,
    DateOnly? Date,
    MilkShift? Shift,
    decimal? QuantityKg,
    MilkImportRowStatus Status,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <param name="CreateKg">Yazılacak yeni kayıtların toplam kg'ı (önizlemede "şu kadar süt eklenecek" kontrolü için).</param>
public sealed record MilkImportSummary(int TotalRows, int Create, int Unchanged, int Error, int WarningCount, decimal CreateKg);

/// <param name="Applied">Gerçekten yazıldı mı? Önizlemede her zaman false; içe aktarmada yalnızca hiç hata yoksa true.</param>
public sealed record MilkImportReport(bool Applied, MilkImportSummary Summary, IReadOnlyList<MilkImportRowResult> Rows);

public sealed class MilkImportOptions
{
    /// <summary>Üye listesinden (5.000) yüksek: bir ayın iki vardiyalık kaydı büyük bir kooperatifte binleri bulabilir. 5 MB dosya sınırı ve 20 MB açılım sınırı yine geçerlidir.</summary>
    public const int MaxRows = 10_000;
}

/// <summary>Excel'den okunmuş, henüz doğrulanmamış satır (hücreler metin).</summary>
internal sealed record RawMilkRow(int RowNumber, string Date, string Shift, string MemberCode, string Quantity, string Worker, string RecordId);
