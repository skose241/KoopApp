using System.Text.Json.Serialization;

namespace KoopApp.Api.Features.Members.Import;

/// <summary>Satırın içe aktarmadaki sonucu.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MemberImportRowStatus
{
    /// <summary>Yeni üye oluşturulacak/oluşturuldu.</summary>
    Create,

    /// <summary>Var olan üyenin ad/telefon/mahalle bilgisi güncellenecek/güncellendi.</summary>
    Update,

    /// <summary>Var olan üye ile aynı; yapılacak bir şey yok.</summary>
    Unchanged,

    /// <summary>Satırda hata var; hata olan bir dosyada hiçbir satır yazılmaz.</summary>
    Error,
}

/// <param name="RowNumber">Excel'deki satır numarası (1 tabanlı).</param>
/// <param name="MemberCode">Okunabildiyse üye kodu; yoksa null.</param>
/// <param name="FullName">Dosyadaki ad (önizleme tablosu için). Kişisel veridir ama raporu yalnızca dosyayı yükleyen, içe aktarma yetkisi olan kişi görür. TC/telefon yine raporda yoktur.</param>
public sealed record MemberImportRowResult(
    int RowNumber,
    string? MemberCode,
    string? FullName,
    MemberImportRowStatus Status,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

public sealed record MemberImportSummary(int TotalRows, int Create, int Update, int Unchanged, int Error, int WarningCount);

/// <param name="Applied">Gerçekten yazıldı mı? Önizlemede her zaman false; içe aktarmada yalnızca hiç hata yoksa true.</param>
/// <param name="OpeningBalancePeriod">İstekte verilen dönem (yyyy-MM).</param>
public sealed record MemberImportReport(
    bool Applied,
    string OpeningBalancePeriod,
    MemberImportSummary Summary,
    IReadOnlyList<MemberImportRowResult> Rows);

public sealed class MemberImportOptions
{
    public const string SectionName = "MemberImport";

    public const long MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxRows = 5000;

    /// <summary>
    /// false iken TC kontrol hanesi hatası uyarı olur ve satır yine alınır. YALNIZCA geliştirme içindir:
    /// örnek veri algoritmaya uymayan sahte TC içerir. Production'da false ile uygulama açılmaz.
    /// </summary>
    public bool ValidateNationalIdChecksum { get; set; } = true;
}

/// <summary>Excel'den okunmuş, henüz doğrulanmamış satır (hücreler metin olarak).</summary>
internal sealed record RawMemberRow(
    int RowNumber, string Code, string NationalId, string FullName, string Phone, string Neighborhood, string Balance);

/// <summary>Doğrulanmış, normalize edilmiş satır. NationalId açık metindir: yalnızca bellekte, loglanmaz.</summary>
internal sealed record ParsedMemberRow(
    int RowNumber, string Code, string NationalId, string FullName, string PhoneE164, string Neighborhood, decimal Balance);
