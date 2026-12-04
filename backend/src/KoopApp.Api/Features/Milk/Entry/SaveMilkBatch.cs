using System.Text.Json.Serialization;
using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Domain.Milk;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Entry;

/// <param name="ClientRecordId">İstemcinin ürettiği benzersiz kimlik (çift kaydı önler; mobil offline eşitleme de buna dayanır).</param>
public sealed record MilkEntryInput(Guid ClientRecordId, Guid MemberId, DateOnly Date, MilkShift Shift, decimal QuantityKg, string? Note = null);

public sealed record SaveMilkBatchCommand(IReadOnlyList<MilkEntryInput> Entries);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MilkEntryStatus
{
    /// <summary>Yeni kayıt yazıldı.</summary>
    Saved,

    /// <summary>Bu istemci kimliği daha önce işlenmişti; yeniden yazılmadı, ilk sonuç döndü (idempotent).</summary>
    AlreadySaved,

    /// <summary>Satır reddedildi; ErrorCode/Message nedeni söyler. Diğer satırlar etkilenmez.</summary>
    Rejected,
}

/// <param name="RecordId">Saved/AlreadySaved'da kaydın kimliği.</param>
/// <param name="QuantityKg">Saved/AlreadySaved'da KAYITLI miktar.</param>
/// <param name="ErrorCode">Rejected'da makine kodu (bkz. MilkErrorCodes).</param>
public sealed record MilkEntryResult(
    Guid ClientRecordId, Guid MemberId, DateOnly Date, MilkShift Shift,
    MilkEntryStatus Status, Guid? RecordId, decimal? QuantityKg, string? ErrorCode, string? Message);

public sealed record SaveMilkBatchSummary(int Total, int Saved, int AlreadySaved, int Rejected);

public sealed record SaveMilkBatchResult(SaveMilkBatchSummary Summary, IReadOnlyList<MilkEntryResult> Results);

public sealed class SaveMilkBatchValidator : AbstractValidator<SaveMilkBatchCommand>
{
    public const int MaxEntries = 1000;

    public SaveMilkBatchValidator()
    {
        RuleFor(x => x.Entries).NotNull().NotEmpty().WithMessage("En az bir kayıt gerekli.")
            .Must(e => e is null || e.Count <= MaxEntries).WithMessage($"Tek istekte en fazla {MaxEntries} kayıt gönderilebilir.")
            // Boş (null) satır alt kurallarda atlanır ve işleyicide 500'e yol açardı; isteği baştan reddet.
            .Must(e => e is null || e.All(x => x is not null)).WithMessage("Kayıt listesinde boş satır olamaz.");
        RuleForEach(x => x.Entries).ChildRules(entry =>
        {
            entry.RuleFor(e => e.ClientRecordId).NotEqual(Guid.Empty).WithMessage("Her kayıt bir istemci kayıt kimliği (ClientRecordId) taşımalı.");
            entry.RuleFor(e => e.MemberId).NotEqual(Guid.Empty).WithMessage("Üye gerekli.");
            entry.RuleFor(e => e.Shift).IsInEnum().WithMessage("Vardiya geçersiz.");
        });
    }
}

/// <summary>
/// Vardiya tablosundan (ya da mobilden) gelen birden çok süt kaydını yazar.
/// KARAR: hepsi-ya-da-hiçbiri DEĞİL, satır bazlı. Neden: tabloda 60 satırdan biri hatalıysa (ör. o üyenin kaydı zaten girilmiş) diğer 59'unun
/// kaybolması ya da tablonun baştan doldurulması zarar verir; mobil offline eşitlemede bir satırın hatası kuyruğun geri kalanını
/// kilitlememeli. Her satırın sonucu açıkça döner. (Excel içe aktarma bunun tersidir: orada hepsi-ya-da-hiçbiri geçerlidir.)
/// </summary>
internal sealed class SaveMilkBatchHandler(
    KoopAppDbContext db, ICurrentUser user, TimeProvider time, IMilkPeriodLock periodLock)
    : ICommandHandler<SaveMilkBatchCommand, Outcome<SaveMilkBatchResult>>
{
    public async Task<Outcome<SaveMilkBatchResult>> HandleAsync(SaveMilkBatchCommand command, CancellationToken cancellationToken)
    {
        var access = await MilkEntryAccess.ResolveAsync(user, cancellationToken);
        if (!access.CanCreate || user.UserId is not { } userId)
        {
            return Outcome<SaveMilkBatchResult>.Fail(ApiFailure.Forbidden("Süt kaydı girme yetkiniz yok.", MilkErrorCodes.Forbidden));
        }

        var now = time.GetUtcNow().UtcDateTime;
        var today = TurkeyTime.Today(time);
        var entries = command.Entries;

        // --- Toplu okuma: satır başına sorgu atılmaz ---
        var clientIds = entries.Select(e => e.ClientRecordId).Distinct().ToList();
        var memberIds = entries.Select(e => e.MemberId).Distinct().ToList();
        var dates = entries.Select(e => e.Date).Distinct().ToList();

        var byClientId = (await db.MilkRecords.AsNoTracking().Where(r => clientIds.Contains(r.ClientRecordId)).ToListAsync(cancellationToken))
            .ToDictionary(r => r.ClientRecordId);
        var members = await db.Members.AsNoTracking().Where(m => memberIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.IsActive, cancellationToken);
        var activeByKey = (await db.MilkRecords.AsNoTracking()
                .Where(r => r.DeletedAtUtc == null && memberIds.Contains(r.MemberId) && dates.Contains(r.Date))
                .Select(r => new { r.MemberId, r.Date, r.Shift, r.QuantityKg })
                .ToListAsync(cancellationToken))
            .ToDictionary(r => (r.MemberId, r.Date, r.Shift), r => r.QuantityKg);

        var results = new MilkEntryResult?[entries.Count];
        var accepted = new List<(int Index, MilkRecord Record)>();
        var batchByClientId = new Dictionary<Guid, (MilkEntryInput Input, Guid RecordId)>();
        var batchKeys = new Dictionary<(Guid, DateOnly, MilkShift), decimal>();
        var lockCache = new Dictionary<DateOnly, bool>();

        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];

            // 1) Aynı istemci kimliği daha önce (veritabanında ya da bu istekte) işlendi mi? -> idempotent yanıt.
            if (byClientId.TryGetValue(e.ClientRecordId, out var stored))
            {
                results[i] = SameContent(stored.MemberId, stored.Date, stored.Shift, stored.QuantityKg, e)
                    ? Replay(e, stored.Id, stored.QuantityKg, stored.IsDeleted ? "Bu kayıt daha önce işlendi (sonradan silinmiş); yeniden yazılmadı." : null)
                    : Reject(e, MilkErrorCodes.ClientIdConflict, "Bu istemci kayıt kimliği farklı içerikli başka bir kayıtla kullanılmış.");
                continue;
            }

            if (batchByClientId.TryGetValue(e.ClientRecordId, out var earlier))
            {
                results[i] = SameContent(earlier.Input.MemberId, earlier.Input.Date, earlier.Input.Shift, earlier.Input.QuantityKg, e)
                    ? Replay(e, earlier.RecordId, earlier.Input.QuantityKg, null)
                    : Reject(e, MilkErrorCodes.ClientIdConflict, "Bu istemci kayıt kimliği aynı istekte farklı içerikle tekrar kullanılmış.");
                continue;
            }

            // 2) Satır doğrulamaları (hepsi satır bazlı ret).
            var rejection = await ValidateAsync(e, access, today, members, lockCache, cancellationToken);
            if (rejection is not null)
            {
                results[i] = rejection;
                continue;
            }

            var key = (e.MemberId, e.Date, e.Shift);
            if (activeByKey.TryGetValue(key, out var existingKg) || batchKeys.TryGetValue(key, out existingKg))
            {
                var code = batchKeys.ContainsKey(key) ? MilkErrorCodes.DuplicateInRequest : MilkErrorCodes.RecordExists;
                results[i] = Reject(e, code,
                    $"Bu üye için bu tarih ve vardiyada zaten kayıt var ({existingKg:0.##} kg). İkinci kayıt açılmaz; düzeltme gerekiyorsa mevcut kaydı düzeltin.");
                continue;
            }

            var record = new MilkRecord
            {
                ClientRecordId = e.ClientRecordId,
                MemberId = e.MemberId,
                Date = e.Date,
                Shift = e.Shift,
                QuantityKg = e.QuantityKg,
                Source = MilkSource.Employee,
                EnteredByUserId = userId,
                Note = string.IsNullOrWhiteSpace(e.Note) ? null : e.Note.Trim(),
                CreatedAtUtc = now,
            };
            accepted.Add((i, record));
            batchByClientId[e.ClientRecordId] = (e, record.Id);
            batchKeys[key] = e.QuantityKg;
        }

        await SaveAcceptedAsync(accepted, entries, results, cancellationToken);

        var finalResults = results.Select(r => r!).ToList();
        var summary = new SaveMilkBatchSummary(
            finalResults.Count,
            finalResults.Count(r => r.Status == MilkEntryStatus.Saved),
            finalResults.Count(r => r.Status == MilkEntryStatus.AlreadySaved),
            finalResults.Count(r => r.Status == MilkEntryStatus.Rejected));
        return Outcome<SaveMilkBatchResult>.Ok(new SaveMilkBatchResult(summary, finalResults));
    }

    private async Task<MilkEntryResult?> ValidateAsync(
        MilkEntryInput e, MilkEntryAccess access, DateOnly today, Dictionary<Guid, bool> members,
        Dictionary<DateOnly, bool> lockCache, CancellationToken ct)
    {
        if (e.Note is { } note && note.Trim().Length > MilkRules.MaxNoteLength)
        {
            return Reject(e, MilkErrorCodes.NoteTooLong, $"Not en fazla {MilkRules.MaxNoteLength} karakter olabilir.");
        }

        switch (MilkRules.CheckQuantity(e.QuantityKg))
        {
            case MilkRules.QuantityCheck.NotPositive:
                return Reject(e, MilkErrorCodes.QuantityInvalid, "Miktar 0'dan büyük olmalı (süt vermeyen üye için kayıt açılmaz; satırı boş bırakın).");
            case MilkRules.QuantityCheck.TooManyDecimals:
                return Reject(e, MilkErrorCodes.QuantityInvalid, "Miktar en fazla 2 ondalık basamaklı olabilir.");
            case MilkRules.QuantityCheck.TooLarge:
                return Reject(e, MilkErrorCodes.QuantityTooLarge,
                    $"Miktar tek vardiyada en fazla {MilkRules.MaxKgPerShift:0} kg olabilir; yanlış yazım olabilir, kontrol edin.");
        }

        switch (MilkRules.CheckEntryDate(e.Date, today, access.CanBackdate))
        {
            case EntryDateCheck.InFuture:
                return Reject(e, MilkErrorCodes.DateInFuture, "Gelecek tarihe süt kaydı girilemez.");
            case EntryDateCheck.TooOldForEmployee:
                return Reject(e, MilkErrorCodes.DateTooOld, "Yalnızca bugün ve dün için kayıt girebilirsiniz; daha eski tarihleri Muhasebe girer.");
        }

        if (!members.TryGetValue(e.MemberId, out var isActive))
        {
            return Reject(e, MilkErrorCodes.MemberNotFound, "Üye bulunamadı.");
        }

        if (!isActive)
        {
            return Reject(e, MilkErrorCodes.MemberInactive, "Üye pasif; pasif üye için süt kaydı girilemez.");
        }

        if (!lockCache.TryGetValue(e.Date, out var locked))
        {
            locked = lockCache[e.Date] = await periodLock.IsLockedAsync(e.Date, ct);
        }

        return locked ? Reject(e, MilkErrorCodes.PeriodLocked, "Bu tarihin ayı kilitli (hakediş onaylanmış); kayıt eklenemez.") : null;
    }

    /// <summary>
    /// Kabul edilen satırları tek SaveChanges (tek transaction + audit) ile yazar. Yarış durumunda (başka bir istek aynı anahtarı az önce yazdı)
    /// benzersiz indeks ihlali olur: o zaman satır satır yazılır ve yalnızca çakışan satır reddedilir.
    /// </summary>
    private async Task SaveAcceptedAsync(
        List<(int Index, MilkRecord Record)> accepted, IReadOnlyList<MilkEntryInput> entries, MilkEntryResult?[] results, CancellationToken ct)
    {
        if (accepted.Count == 0)
        {
            return;
        }

        db.MilkRecords.AddRange(accepted.Select(a => a.Record));
        try
        {
            await db.SaveChangesAsync(ct);
            foreach (var (index, record) in accepted)
            {
                results[index] = new MilkEntryResult(record.ClientRecordId, record.MemberId, record.Date, record.Shift,
                    MilkEntryStatus.Saved, record.Id, record.QuantityKg, null, null);
            }

            return;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear(); // başarısız denemenin izlenen kayıtları (audit dahil) atılır
        }

        foreach (var (index, record) in accepted)
        {
            db.MilkRecords.Add(record);
            try
            {
                await db.SaveChangesAsync(ct);
                results[index] = new MilkEntryResult(record.ClientRecordId, record.MemberId, record.Date, record.Shift,
                    MilkEntryStatus.Saved, record.Id, record.QuantityKg, null, null);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
                var input = entries[index];
                var winner = await db.MilkRecords.AsNoTracking().FirstOrDefaultAsync(r => r.ClientRecordId == record.ClientRecordId, ct);
                results[index] = winner is not null && SameContent(winner.MemberId, winner.Date, winner.Shift, winner.QuantityKg, input)
                    ? Replay(input, winner.Id, winner.QuantityKg, null)
                    : Reject(input, MilkErrorCodes.RecordExists,
                        "Bu üye için bu tarih ve vardiyada az önce başka bir kayıt girildi; mevcut kaydı kontrol edin.");
            }
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
        => ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation };

    private static bool SameContent(Guid memberId, DateOnly date, MilkShift shift, decimal kg, MilkEntryInput e)
        => memberId == e.MemberId && date == e.Date && shift == e.Shift && kg == e.QuantityKg;

    private static MilkEntryResult Replay(MilkEntryInput e, Guid recordId, decimal kg, string? message)
        => new(e.ClientRecordId, e.MemberId, e.Date, e.Shift, MilkEntryStatus.AlreadySaved, recordId, kg, null, message);

    private static MilkEntryResult Reject(MilkEntryInput e, string code, string message)
        => new(e.ClientRecordId, e.MemberId, e.Date, e.Shift, MilkEntryStatus.Rejected, null, null, code, message);
}
