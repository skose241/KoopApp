using KoopApp.Api.Features.Imports;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Domain.Milk;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Import;

internal sealed class PlannedMilkRow
{
    public required int RowNumber { get; init; }
    public string? MemberCode { get; set; }
    public Guid? MemberId { get; set; }
    public DateOnly? Date { get; set; }
    public MilkShift? Shift { get; set; }
    public decimal? QuantityKg { get; set; }
    public string? Note { get; set; }
    public MilkImportRowStatus Status { get; set; }
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
}

internal sealed class MilkImportPlan(List<PlannedMilkRow> rows)
{
    public IReadOnlyList<PlannedMilkRow> Rows { get; } = rows;
    public bool HasErrors => Rows.Any(r => r.Status == MilkImportRowStatus.Error);

    public MilkImportSummary Summary() => new(
        Rows.Count,
        Rows.Count(r => r.Status == MilkImportRowStatus.Create),
        Rows.Count(r => r.Status == MilkImportRowStatus.Unchanged),
        Rows.Count(r => r.Status == MilkImportRowStatus.Error),
        Rows.Sum(r => r.Warnings.Count),
        Rows.Where(r => r.Status == MilkImportRowStatus.Create).Sum(r => r.QuantityKg ?? 0m));

    public MilkImportReport ToReport(bool applied) => new(
        applied,
        Summary(),
        Rows.Select(r => new MilkImportRowResult(r.RowNumber, r.MemberCode, r.Date, r.Shift, r.QuantityKg, r.Status, r.Errors, r.Warnings)).ToList());
}

/// <summary>
/// Geçmiş süt kayıtları Excel'ini okuyup doğrular; veritabanıyla karşılaştırarak her satır için Create/Unchanged/Error kararını verir.
/// HİÇBİR ŞEY YAZMAZ: önizleme ve gerçek içe aktarma aynı analizi kullanır.
/// </summary>
// Tekrar yüklenebilirlik (belge §5): aynı üye + tarih + vardiya için aynı miktar atlanır; FARKLI miktar sessizce üzerine yazılmaz, hata satırı olur.
// Tarih kuralı: gelecek yok. Çalışanın "bugün/dün" sınırı burada GEÇERLİ DEĞİL: içe aktarma yalnızca Muhasebe'dir (geçmiş tarihli ekleme yetkisi).
internal sealed class MilkImportAnalyzer(KoopAppDbContext db, TimeProvider time, IMilkPeriodLock periodLock)
{
    public async Task<MilkImportPlan> AnalyzeAsync(Stream content, CancellationToken cancellationToken)
    {
        var raw = MilkSheetReader.Read(content);
        var today = TurkeyTime.Today(time);

        // 1) Satır başına biçim kontrolleri (veritabanına bakmaz).
        var rows = new List<PlannedMilkRow>(raw.Count);
        foreach (var r in raw)
        {
            var row = new PlannedMilkRow { RowNumber = r.RowNumber };
            rows.Add(row);

            var code = r.MemberCode.Trim().ToUpperInvariant();
            row.MemberCode = code.Length == 0 ? null : code;
            if (code.Length == 0)
            {
                row.Errors.Add("Üye kodu boş.");
            }

            if (!ExcelSupport.TryParseDate(r.Date, out var date))
            {
                row.Errors.Add("Tarih geçersiz (beklenen biçim: 01.11.2026).");
            }
            else
            {
                row.Date = date;
                if (date > today)
                {
                    row.Errors.Add("Gelecek tarihe süt kaydı girilemez.");
                }
            }

            var shift = ParseShift(r.Shift);
            if (shift is null)
            {
                row.Errors.Add("Vardiya tanınmadı (beklenen: Sabah ya da Akşam).");
            }
            else
            {
                row.Shift = shift;
            }

            if (!ExcelSupport.TryParseAmount(r.Quantity, out var kg))
            {
                row.Errors.Add("Miktar geçersiz (yalnızca rakam ve en fazla bir ondalık ayırıcı; binlik ayırıcı kabul edilmez).");
            }
            else
            {
                row.QuantityKg = kg;
                switch (MilkRules.CheckQuantity(kg))
                {
                    case MilkRules.QuantityCheck.NotPositive:
                        row.Errors.Add("Miktar 0'dan büyük olmalı (süt vermeyen üye için kayıt açılmaz; satırı silin).");
                        break;
                    case MilkRules.QuantityCheck.TooManyDecimals:
                        row.Errors.Add("Miktar en fazla 2 ondalık basamaklı olabilir.");
                        break;
                    case MilkRules.QuantityCheck.TooLarge:
                        row.Errors.Add($"Miktar tek vardiyada en fazla {MilkRules.MaxKgPerShift:0} kg olabilir.");
                        break;
                }
            }

            row.Note = BuildNote(r.RecordId, r.Worker);
        }

        // 2) Üye kodları.
        var codes = rows.Where(r => r.MemberCode is not null).Select(r => r.MemberCode!).Distinct().ToList();
        var members = await db.Members.AsNoTracking().Where(m => codes.Contains(m.MemberCode))
            .Select(m => new { m.Id, m.MemberCode, m.IsActive }).ToDictionaryAsync(m => m.MemberCode, cancellationToken);

        foreach (var row in rows.Where(r => r.MemberCode is not null))
        {
            if (!members.TryGetValue(row.MemberCode!, out var member))
            {
                row.Errors.Add($"Üye kodu ({row.MemberCode}) sistemde yok.");
                continue;
            }

            row.MemberId = member.Id;
            if (!member.IsActive)
            {
                // Geçmiş veri: bugün pasif olan üyenin eski kayıtları yine de yüklenebilir.
                row.Warnings.Add("Üye şu an pasif; geçmiş kayıt yine de eklenir.");
            }
        }

        // 3) Kilitli aylar (Faz 3'te hakediş kilidi gelince bu kontrol gerçek olur).
        foreach (var date in rows.Where(r => r.Date is not null && r.Errors.Count == 0).Select(r => r.Date!.Value).Distinct())
        {
            if (await periodLock.IsLockedAsync(date, cancellationToken))
            {
                foreach (var row in rows.Where(r => r.Date == date && r.Errors.Count == 0))
                {
                    row.Errors.Add("Bu tarihin ayı kilitli (hakediş onaylanmış); kayıt eklenemez.");
                }
            }
        }

        // 4) Veritabanı + dosya içi tekrar karşılaştırması (yalnızca hâlâ hatasız satırlar).
        var candidates = rows.Where(r => r.Errors.Count == 0).ToList();
        var existing = new Dictionary<(Guid, DateOnly, MilkShift), decimal>();
        if (candidates.Count > 0)
        {
            var memberIds = candidates.Select(r => r.MemberId!.Value).Distinct().ToList();
            var minDate = candidates.Min(r => r.Date!.Value);
            var maxDate = candidates.Max(r => r.Date!.Value);
            existing = (await db.MilkRecords.AsNoTracking()
                    .Where(r => r.DeletedAtUtc == null && memberIds.Contains(r.MemberId) && r.Date >= minDate && r.Date <= maxDate)
                    .Select(r => new { r.MemberId, r.Date, r.Shift, r.QuantityKg })
                    .ToListAsync(cancellationToken))
                .ToDictionary(r => (r.MemberId, r.Date, r.Shift), r => r.QuantityKg);
        }

        var firstInFile = new Dictionary<(Guid, DateOnly, MilkShift), PlannedMilkRow>();
        foreach (var row in candidates)
        {
            var key = (row.MemberId!.Value, row.Date!.Value, row.Shift!.Value);
            if (existing.TryGetValue(key, out var stored))
            {
                if (stored == row.QuantityKg)
                {
                    row.Status = MilkImportRowStatus.Unchanged;
                    firstInFile.TryAdd(key, row);
                }
                else
                {
                    row.Errors.Add($"Bu üye için bu tarih ve vardiyada farklı bir miktar kayıtlı ({stored:0.##} kg); üzerine yazılmaz. Düzeltmeyi Süt kayıtları ekranından elle yapın.");
                }

                continue;
            }

            if (firstInFile.TryGetValue(key, out var first))
            {
                if (first.QuantityKg == row.QuantityKg)
                {
                    row.Status = MilkImportRowStatus.Unchanged;
                    row.Warnings.Add($"Aynı üye, tarih ve vardiya dosyada daha önce geçti (satır {first.RowNumber}); atlanır.");
                }
                else
                {
                    row.Errors.Add($"Aynı üye, tarih ve vardiya için dosyada farklı bir miktar daha var (satır {first.RowNumber}).");
                }

                continue;
            }

            firstInFile[key] = row;
            row.Status = MilkImportRowStatus.Create;
        }

        foreach (var row in rows.Where(r => r.Errors.Count > 0))
        {
            row.Status = MilkImportRowStatus.Error;
        }

        return new MilkImportPlan(rows);
    }

    internal static MilkShift? ParseShift(string? text) => string.IsNullOrWhiteSpace(text)
        ? null
        : ExcelSupport.Key(text) switch
        {
            "sabah" or "morning" => MilkShift.Morning,
            "aksam" or "evening" => MilkShift.Evening,
            _ => null,
        };

    /// <summary>Excel'deki kayıt kimliği ve "giren çalışan" bilgisi NOT olarak saklanır (belge §5). Not audit'te maskelidir (kişi adı olabilir).</summary>
    internal static string? BuildNote(string recordId, string worker)
    {
        var parts = new List<string>();
        if (recordId.Trim().Length > 0)
        {
            parts.Add($"Excel kayıt: {recordId.Trim()}");
        }

        if (worker.Trim().Length > 0)
        {
            parts.Add($"giren: {worker.Trim()}");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        var note = string.Join("; ", parts);
        return note.Length <= MilkRules.MaxNoteLength ? note : note[..MilkRules.MaxNoteLength];
    }
}
