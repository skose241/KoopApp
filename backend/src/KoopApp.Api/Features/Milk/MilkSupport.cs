using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Domain.Milk;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk;

/// <summary>
/// "Kilitli hakediş ayı" kontrolünün TEK noktası. Faz 3'te hakediş kilidi gelince yalnızca bu arayüzün gerçeklemesi değişir;
/// süt kaydı ekleme/düzeltme/silme ve Excel içe aktarma hep bunu çağırır (belge §2: kilitli aydaki kayıt değiştirilemez).
/// </summary>
public interface IMilkPeriodLock
{
    Task<bool> IsLockedAsync(DateOnly date, CancellationToken cancellationToken);
}

/// <summary>Faz 2: henüz hakediş kilidi yok, hiçbir ay kilitli değil.</summary>
internal sealed class NoMilkPeriodLock : IMilkPeriodLock
{
    public Task<bool> IsLockedAsync(DateOnly date, CancellationToken cancellationToken) => Task.FromResult(false);
}

/// <summary>İsteği yapan kullanıcının üyelik kaydı (çiftçi uçları "yalnızca kendi verisi" için bunu kullanır).</summary>
public interface ICurrentMember
{
    /// <summary>Üye kaydı yoksa (çalışan, admin) null.</summary>
    Task<Guid?> GetMemberIdAsync(CancellationToken cancellationToken);
}

internal sealed class CurrentMember(KoopAppDbContext db, ICurrentUser user) : ICurrentMember
{
    public async Task<Guid?> GetMemberIdAsync(CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return null;
        }

        return await db.Members.AsNoTracking().Where(m => m.UserId == userId).Select(m => (Guid?)m.Id).SingleOrDefaultAsync(cancellationToken);
    }
}

internal static class MilkPrices
{
    /// <summary>Süt ürününün iptal edilmemiş tüm fiyatları (ileri tarihliler dahil; hesap tarihe göre seçer).</summary>
    public static async Task<IReadOnlyList<MilkPrice>> LoadAsync(KoopAppDbContext db, CancellationToken cancellationToken)
        => await db.Prices.AsNoTracking()
            .Where(p => p.ProductId == WellKnownProducts.MilkId && p.CancelledAtUtc == null)
            .OrderBy(p => p.EffectiveFrom)
            .Select(p => new MilkPrice(p.EffectiveFrom, p.UnitPrice))
            .ToListAsync(cancellationToken);
}

/// <summary>Girişi yapanın tarih/yetki durumu.</summary>
internal readonly record struct MilkEntryAccess(bool CanCreate, bool CanBackdate)
{
    public static async Task<MilkEntryAccess> ResolveAsync(ICurrentUser user, CancellationToken ct)
    {
        // Muhasebe "her kaydı ekleme/düzeltme" (Edit.Any) ile geçmiş tarihli de girer; Çalışan yalnızca "kayıt girme" (Create) ile bugün/dün.
        var any = await user.HasPermissionAsync(Permissions.MilkRecordsEditAny, ct);
        var create = await user.HasPermissionAsync(Permissions.MilkRecordsCreate, ct);
        return new MilkEntryAccess(any || create, any);
    }
}

public static class MilkErrorCodes
{
    // Toplu kayıtta satır bazında ve Excel önizlemesinde ortak kullanılır.
    public const string QuantityInvalid = "quantity_invalid";
    public const string QuantityTooLarge = "quantity_too_large";
    public const string RecordExists = "record_exists";
    public const string DateInFuture = "date_in_future";
    public const string DateTooOld = "date_too_old";
    public const string MemberNotFound = "member_not_found";
    public const string MemberInactive = "member_inactive";
    public const string PeriodLocked = "period_locked";
    public const string ClientIdConflict = "client_id_conflict";
    public const string DuplicateInRequest = "duplicate_in_request";
    public const string NoteTooLong = "note_too_long";
    public const string Forbidden = "forbidden";
}

/// <summary>
/// Düzeltme/silme yetkisi (belge §2): Edit.Any her kaydı; Edit.OwnSameDay yalnızca KENDİ girdiği ve KAYDIN GİRİLDİĞİ gün (Türkiye) içinde.
/// Hem tekil düzeltme/silme hem listelerdeki "düzenlenebilir mi" bilgisi bu tek sınıftan çıkar.
/// </summary>
internal sealed class MilkEditAccess
{
    private readonly bool _any;
    private readonly bool _ownSameDay;
    private readonly Guid? _userId;
    private readonly DateOnly _today;

    private MilkEditAccess(bool any, bool ownSameDay, Guid? userId, DateOnly today)
    {
        _any = any;
        _ownSameDay = ownSameDay;
        _userId = userId;
        _today = today;
    }

    public bool HasAnyEditRight => _any || _ownSameDay;

    public static async Task<MilkEditAccess> ResolveAsync(ICurrentUser user, TimeProvider time, CancellationToken ct)
        => new(
            await user.HasPermissionAsync(Permissions.MilkRecordsEditAny, ct),
            await user.HasPermissionAsync(Permissions.MilkRecordsEditOwnSameDay, ct),
            user.UserId,
            TurkeyTime.Today(time));

    public bool CanEdit(Guid? enteredByUserId, DateTime createdAtUtc)
        => _any || (_ownSameDay && _userId is { } me && MilkRules.IsOwnSameDayEdit(enteredByUserId, me, createdAtUtc, _today));

    /// <summary>Reddedilen çalışan için nedenin hangisi olduğunu söyler (arayüz mesajı farklı).</summary>
    public string DenialCode(Guid? enteredByUserId, DateTime createdAtUtc)
        => !_ownSameDay ? Common.Errors.ApiErrorCodes.MilkEditNotOwner
            : enteredByUserId != _userId ? Common.Errors.ApiErrorCodes.MilkEditNotOwner
            : Common.Errors.ApiErrorCodes.MilkEditDayPassed;
}
