using System.Globalization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Features.Members.Import;

internal sealed class PlannedRow
{
    public required int RowNumber { get; init; }
    public string? Code { get; init; }
    public string? FullName { get; init; }
    public MemberImportRowStatus Status { get; set; }
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];

    // Yalnızca hatasız satırlarda dolu:
    public ParsedMemberRow? Parsed { get; init; }
    public string? NationalIdHash { get; init; }
    public Member? Existing { get; set; }

    /// <summary>Üyenin hesabı (TC burada tutulur). Existing doluysa yüklüdür.</summary>
    public ApplicationUser? ExistingUser { get; set; }
}

internal sealed class MemberImportPlan(List<PlannedRow> rows, string periodText)
{
    public IReadOnlyList<PlannedRow> Rows { get; } = rows;
    public string PeriodText { get; } = periodText;
    public bool HasErrors => Rows.Any(r => r.Status == MemberImportRowStatus.Error);

    public MemberImportSummary Summary() => new(
        Rows.Count,
        Rows.Count(r => r.Status == MemberImportRowStatus.Create),
        Rows.Count(r => r.Status == MemberImportRowStatus.Update),
        Rows.Count(r => r.Status == MemberImportRowStatus.Unchanged),
        Rows.Count(r => r.Status == MemberImportRowStatus.Error),
        Rows.Sum(r => r.Warnings.Count));

    public MemberImportReport ToReport(bool applied) => new(
        applied,
        PeriodText,
        Summary(),
        Rows.OrderBy(r => r.RowNumber)
            .Select(r => new MemberImportRowResult(r.RowNumber, r.Code, r.FullName, r.Status, r.Errors, r.Warnings))
            .ToList());
}

/// <summary>
/// Dosyayı okuyup doğrular ve veritabanıyla karşılaştırarak her satır için Create/Update/Unchanged/Error kararını verir.
/// HİÇBİR ŞEY YAZMAZ: önizleme ve gerçek içe aktarma aynı analizi kullanır, böylece "önizlemede gördüğün = yazılan" olur.
/// </summary>
internal sealed class MemberImportAnalyzer(
    KoopAppDbContext db, INationalIdProtector protector, IOptions<MemberImportOptions> options)
{
    public async Task<MemberImportPlan> AnalyzeAsync(Stream content, string periodText, CancellationToken cancellationToken)
    {
        var raw = MemberImportSheetReader.Read(content);
        var validateChecksum = options.Value.ValidateNationalIdChecksum;

        // 1) Satır başına biçim kontrolleri.
        var rows = new List<PlannedRow>(raw.Count);
        foreach (var r in raw)
        {
            var v = MemberImportRowValidator.Validate(r, validateChecksum);
            var row = new PlannedRow
            {
                RowNumber = r.RowNumber,
                Code = v.Code,
                FullName = string.IsNullOrWhiteSpace(r.FullName) ? null : r.FullName,
                Parsed = v.Row,
                NationalIdHash = v.Row is null ? null : protector.ComputeLookupHash(v.Row.NationalId),
            };
            row.Errors.AddRange(v.Errors);
            row.Warnings.AddRange(v.Warnings);
            rows.Add(row);
        }

        // 2) Dosya içi tekrarlar: ilk görülen satır geçerli kalır, sonrakiler hata alır.
        FlagDuplicates(rows, r => r.Parsed?.Code, "Üye kodu");
        FlagDuplicates(rows, r => r.NationalIdHash, "TC kimlik no");
        FlagDuplicates(rows, r => r.Parsed?.PhoneE164, "Cep telefonu");

        // 3) Veritabanıyla karşılaştırma (yalnızca hâlâ hatasız satırlar).
        var candidates = rows.Where(r => r.Errors.Count == 0).Select(r => r.Parsed!).ToList();
        var codes = candidates.Select(c => c.Code).ToList();
        var hashes = rows.Where(r => r.Errors.Count == 0).Select(r => r.NationalIdHash!).ToList();
        var phones = candidates.Select(c => c.PhoneE164).ToList();

        // TC kullanıcı seviyesindedir: üye kaydı olmayan bir kullanıcı (personel) aynı TC'yi taşıyabilir; onu da yakalamak için
        // eşleşmeyi Users üzerinden yaparız.
        var existing = await db.Members.Include(m => m.User)
            .Where(m => codes.Contains(m.MemberCode) || phones.Contains(m.PhoneNumber) || hashes.Contains(m.User!.NationalIdHash!))
            .ToListAsync(cancellationToken);
        var byCode = existing.ToDictionary(m => m.MemberCode);
        var byHash = existing.Where(m => m.User!.NationalIdHash is not null).ToDictionary(m => m.User!.NationalIdHash!);
        var byPhone = existing.ToDictionary(m => m.PhoneNumber);
        var nonMemberHashOwners = (await db.Users.AsNoTracking()
                .Where(u => u.NationalIdHash != null && hashes.Contains(u.NationalIdHash) && !db.Members.Any(m => m.UserId == u.Id))
                .Select(u => u.NationalIdHash!)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        // Telefon tek hesaba aittir: üye kaydı olmayan bir kullanıcının (personel) telefonu da çakışma sayılır.
        var nonMemberPhoneOwners = (await db.Users.AsNoTracking()
                .Where(u => u.PhoneNumber != null && phones.Contains(u.PhoneNumber) && !db.Members.Any(m => m.UserId == u.Id))
                .Select(u => u.PhoneNumber!)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var existingIds = existing.Select(m => m.Id).ToList();
        var balances = await db.MemberOpeningBalances.AsNoTracking()
            .Where(b => existingIds.Contains(b.MemberId))
            .ToDictionaryAsync(b => b.MemberId, b => b.Amount, cancellationToken);

        foreach (var row in rows.Where(r => r.Errors.Count == 0))
        {
            var p = row.Parsed!;
            byCode.TryGetValue(p.Code, out var sameCode);

            if (sameCode is not null)
            {
                row.Existing = sameCode;
                row.ExistingUser = sameCode.User;

                // Kimlik sessizce değişmemeli: aynı üye kodu başka bir TC ile gelirse (yanlış kişi/veri kayması olabilir) durdurulur.
                if (sameCode.User!.NationalIdHash != row.NationalIdHash)
                {
                    row.Errors.Add($"Bu üye koduna kayıtlı TC kimlik no, dosyadakinden farklı (dosyadaki: {NationalIdValidator.Mask(p.NationalId)}). Kimlik bilgisi içe aktarmayla değiştirilmez.");
                }
            }
            else if (byHash.TryGetValue(row.NationalIdHash!, out var otherByNationalId))
            {
                row.Errors.Add($"TC kimlik no ({NationalIdValidator.Mask(p.NationalId)}) başka bir üye koduna ({otherByNationalId.MemberCode}) kayıtlı.");
            }
            else if (sameCode is null && nonMemberHashOwners.Contains(row.NationalIdHash!))
            {
                // Aynı TC'li bir personel hesabı var; sessizce ikinci hesap açmak (TC benzersizliği) mümkün değil.
                row.Errors.Add($"TC kimlik no ({NationalIdValidator.Mask(p.NationalId)}) üye olmayan başka bir kullanıcıya kayıtlı.");
            }

            if (byPhone.TryGetValue(p.PhoneE164, out var otherByPhone) && otherByPhone.MemberCode != p.Code)
            {
                row.Errors.Add($"Cep telefonu başka bir üye koduna ({otherByPhone.MemberCode}) kayıtlı.");
            }

            if (!byPhone.ContainsKey(p.PhoneE164) && nonMemberPhoneOwners.Contains(p.PhoneE164))
            {
                row.Errors.Add("Cep telefonu üye olmayan başka bir kullanıcıya kayıtlı.");
            }

            // Hesap ele geçirmeye karşı: OTP kayıtlı telefona gider; aktif hesabın telefonunu toplu işlemle (Excel) değiştirebilen kişi
            // o hesabı ele geçirebilir. Telefon değişikliği ayrı ve doğrulamalı bir işlemle yapılmalı.
            // PendingActivation hesaplarda düzeltme SERBEST: henüz kimse OTP almadı/şifre belirlemedi, ilk yüklemedeki yanlış
            // numaraların düzeltilmesi gerekebilir (kimsenin ele geçirebileceği bir hesap yok).
            if (sameCode is not null && sameCode.PhoneNumber != p.PhoneE164 && sameCode.User!.AccountStatus != AccountStatus.PendingActivation)
            {
                row.Errors.Add("Aktif hesabı olan üyenin telefonu Excel ile değiştirilemez.");
            }

            if (row.Errors.Count > 0)
            {
                continue;
            }

            if (sameCode is null)
            {
                row.Status = MemberImportRowStatus.Create;
                continue;
            }

            var changed = sameCode.FullName != p.FullName || sameCode.PhoneNumber != p.PhoneE164 || sameCode.Neighborhood != p.Neighborhood;
            row.Status = changed ? MemberImportRowStatus.Update : MemberImportRowStatus.Unchanged;

            // Açılış bakiyesi yalnızca ilk oluşturmada yazılır; farklı değer sessizce yok sayılmasın, uyarı çıksın.
            if (balances.TryGetValue(sameCode.Id, out var stored) && stored != p.Balance)
            {
                // Tutarlar yazılmaz: mali değer uyarı metnine (ve oradan loglara/ekranlara) sızmasın; Admin gibi mali veriyi
                // görmemesi gereken biri de dosyayı yükleyebilir.
                row.Warnings.Add("Dosyadaki açılış bakiyesi kayıtlı değerden farklı; açılış bakiyesi içe aktarmayla değiştirilmez.");
            }
        }

        foreach (var row in rows.Where(r => r.Errors.Count > 0))
        {
            row.Status = MemberImportRowStatus.Error;
        }

        return new MemberImportPlan(rows, periodText);
    }

    private static void FlagDuplicates(List<PlannedRow> rows, Func<PlannedRow, string?> key, string label)
    {
        var firstSeen = new Dictionary<string, int>();
        foreach (var row in rows)
        {
            var k = key(row);
            if (k is null)
            {
                continue;
            }

            if (firstSeen.TryGetValue(k, out var firstRow))
            {
                row.Errors.Add($"{label} dosyada tekrar ediyor (ilk geçtiği satır: {firstRow}).");
            }
            else
            {
                firstSeen[k] = row.RowNumber;
            }
        }
    }
}
