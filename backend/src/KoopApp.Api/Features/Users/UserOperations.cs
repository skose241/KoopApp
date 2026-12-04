using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KoopApp.Api.Features.Users;

/// <summary>İş kuralı ihlalleri. Her biri sabit bir HTTP durumu + makine kodu alır (bkz. <see cref="UserProblems"/>).</summary>
public enum UserFailure
{
    None = 0,
    UserNotFound,
    RoleNotFound,
    ProposalNotFound,
    NationalIdInUse,
    PhoneInUse,
    PhoneUnchanged,
    AdminFinancialConflict,
    LastAdmin,
    RoleAlreadyAssigned,
    RoleNotAssigned,
    ProposalExists,
    ProposalNotPending,
    RoleUnassignable,
    NoNationalId,
    InvalidCode,
    OtpCooldown,
    RateLimited,
    SmsUnavailable,
}

/// <summary>
/// İş kuralı sonucu (istisna değil): kural ihlali beklenen bir durumdur ve 4xx'e çevrilir; log'a hata olarak yazılmaz.
/// </summary>
public sealed record UserResult<T>(T? Value, UserFailure Failure = UserFailure.None, TimeSpan? RetryAfter = null)
{
    public bool Succeeded => Failure == UserFailure.None;

    public static UserResult<T> Ok(T value) => new(value);

    public static UserResult<T> Fail(UserFailure failure, TimeSpan? retryAfter = null) => new(default, failure, retryAfter);
}

/// <summary>Kural ihlallerini tek biçimli ProblemDetails'e çevirir. Mesajlar kişisel veri (TC/telefon/ad) içermez.</summary>
public static class UserProblems
{
    public static IResult ToHttp<T>(UserResult<T> result, Func<T, IResult> onSuccess)
        => result.Succeeded ? onSuccess(result.Value!) : Problem(result.Failure, result.RetryAfter);

    public static IResult Problem(UserFailure failure, TimeSpan? retryAfter = null)
    {
        var seconds = retryAfter is { } r ? (int)Math.Ceiling(r.TotalSeconds) : (int?)null;
        return failure switch
        {
            UserFailure.UserNotFound => Result(404, "Kullanıcı bulunamadı", "Kullanıcı bulunamadı.", ApiErrorCodes.NotFound),
            UserFailure.RoleNotFound => Result(404, "Rol bulunamadı", "Rol bulunamadı.", ApiErrorCodes.NotFound),
            UserFailure.ProposalNotFound => Result(404, "Öneri bulunamadı", "Rol atama önerisi bulunamadı.", ApiErrorCodes.NotFound),
            UserFailure.NationalIdInUse => Result(409, "TC kayıtlı", "Bu TC kimlik numarasıyla kayıtlı bir hesap zaten var. Kişi üye ise kullanıcı listesinden bulup rol atayın.", ApiErrorCodes.NationalIdInUse),
            UserFailure.PhoneInUse => Result(409, "Telefon kayıtlı", "Bu telefon numarası başka bir hesaba ait. Bir telefon tek kişiye ait olabilir.", ApiErrorCodes.PhoneInUse),
            UserFailure.PhoneUnchanged => Result(400, "Telefon aynı", "Yeni telefon numarası mevcut numarayla aynı.", ApiErrorCodes.PhoneUnchanged),
            UserFailure.AdminFinancialConflict => Result(409, "Admin ve mali rol birleşemez", "Admin rolü ile mali bir rol aynı kişide olamaz (Admin mali veriye erişemez).", ApiErrorCodes.AdminFinancialConflict),
            UserFailure.LastAdmin => Result(409, "Son Admin", "Sistemde en az bir aktif Admin kalmalı; bu işlem son Admin'i etkiliyor.", ApiErrorCodes.LastAdmin),
            UserFailure.RoleAlreadyAssigned => Result(409, "Rol zaten atanmış", "Bu rol kişide zaten var.", ApiErrorCodes.RoleAlreadyAssigned),
            UserFailure.RoleNotAssigned => Result(409, "Rol kişide yok", "Bu rol kişide yok.", ApiErrorCodes.RoleNotAssigned),
            UserFailure.ProposalExists => Result(409, "Bekleyen öneri var", "Bu kişi ve rol için zaten bekleyen bir öneri var.", ApiErrorCodes.ProposalExists),
            UserFailure.ProposalNotPending => Result(409, "Öneri beklemede değil", "Öneri artık beklemede değil (karar verilmiş ya da geri çekilmiş).", ApiErrorCodes.ProposalNotPending),
            UserFailure.RoleUnassignable => Result(409, "Rol atanamaz", "Bu rol hem Admin hem mali izin içerdiği için hiçbir kişiye atanamaz.", ApiErrorCodes.RoleUnassignable),
            UserFailure.NoNationalId => Result(409, "TC yok", "Bu hesabın TC kimlik numarası yok; telefon değişikliği yapılamaz.", ApiErrorCodes.NoNationalId),
            UserFailure.InvalidCode => Result(400, "Doğrulama başarısız", "Doğrulama kodu hatalı ya da süresi dolmuş. Yeni bir kod isteyebilirsiniz.", ApiErrorCodes.InvalidCode),
            UserFailure.OtpCooldown => Result(429, "Çok sık istek", "Yeni kod için lütfen biraz bekleyin.", ApiErrorCodes.OtpCooldown, seconds ?? 60),
            UserFailure.RateLimited => Result(429, "Çok sık istek", "Bu telefon için çok fazla kod istendi. Lütfen biraz bekleyip tekrar deneyin.", ApiErrorCodes.RateLimited, seconds ?? 60),
            UserFailure.SmsUnavailable => Result(503, "SMS gönderilemedi", "Doğrulama kodu SMS ile gönderilemedi. Lütfen biraz sonra tekrar deneyin.", ApiErrorCodes.SmsUnavailable),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
        };
    }

    private static IResult Result(int status, string title, string detail, string code, int? retryAfterSeconds = null)
        => ApiProblem.Result(status, title, detail, code, retryAfterSeconds);
}

/// <summary>Rolün sınıflandırılmış hali (izin içeriğinden).</summary>
internal sealed record RoleInfo(Guid Id, string Name, string DisplayName, RoleKind Kind)
{
    public bool IsFinancial => Kind.IsFinancial;
    public bool IsAdmin => Kind.IsAdmin;
}

/// <summary>Kullanıcı/rol yönetiminin paylaştığı okuma ve kilit yardımcıları.</summary>
internal static class AccessSupport
{
    // Rastgele ama sabit bir anahtar (pg_advisory_xact_lock). Tüm rol/öneri/pasifleştirme değişiklikleri BU kilitle sıralanır.
    private const long AdvisoryLockKey = 0x4B4F4F5041434345;

    /// <summary>
    /// Transaction açar ve rol-yetki değişikliklerini sıraya sokan kilidi alır (transaction bitince otomatik bırakılır).
    /// Neden: "son Admin korunur" ve "Admin + mali birleşemez" kuralları okuyup-sonra-yazar; iki eşzamanlı istek (iki Admin birbirinin
    /// rolünü kaldırır; öneri onayı ile Admin rolü ataması aynı anda) kuralı birlikte aşabilirdi. Bunlar seyrek yönetim işlemleridir,
    /// kilit maliyeti önemsizdir.
    /// </summary>
    public static async Task<IDbContextTransaction> BeginLockedAsync(KoopAppDbContext db, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({AdvisoryLockKey})", cancellationToken);
        return transaction;
    }

    /// <summary>Tüm rolleri izin içeriğine göre sınıflandırarak yükler (az sayıda rol; her işlemde taze okunur).</summary>
    public static async Task<Dictionary<Guid, RoleInfo>> LoadRolesAsync(KoopAppDbContext db, CancellationToken cancellationToken)
    {
        var roles = await db.Roles.AsNoTracking().Select(r => new { r.Id, r.Name, r.DisplayName }).ToListAsync(cancellationToken);
        var claims = await db.RoleClaims.AsNoTracking()
            .Where(c => c.ClaimType == PermissionClaimTypes.Permission && c.ClaimValue != null)
            .Select(c => new { c.RoleId, Permission = c.ClaimValue! })
            .ToListAsync(cancellationToken);
        var byRole = claims.ToLookup(c => c.RoleId, c => c.Permission);

        return roles.ToDictionary(
            r => r.Id,
            r => new RoleInfo(r.Id, r.Name ?? string.Empty, r.DisplayName, RoleClassification.Classify(byRole[r.Id].ToList())));
    }

    /// <summary>
    /// Verilen kullanıcı-rol eşleşmeleri düşünülürken en az bir aktif Admin kalır mı? <paramref name="removedUserId"/> kişisinin
    /// <paramref name="removedRoleId"/> rolü (null = kişinin tüm rolleri etkisiz, yani pasifleştirme) çıkarılmış sayılır.
    /// </summary>
    /// <returns>true = işlemden sonra en az bir aktif Admin kalıyor ya da işlem zaten bir aktif Admin'i azaltmıyor.</returns>
    public static async Task<bool> AnotherActiveAdminRemainsAsync(
        KoopAppDbContext db, IReadOnlyDictionary<Guid, RoleInfo> roles, Guid userId, Guid? removedRoleId, CancellationToken cancellationToken)
    {
        var adminRoleIds = roles.Values.Where(r => r.IsAdmin).Select(r => r.Id).ToList();
        var holders = await db.UserRoles.AsNoTracking()
            .Where(ur => adminRoleIds.Contains(ur.RoleId) && db.Users.Any(u => u.Id == ur.UserId && u.IsActive))
            .Select(ur => new { ur.UserId, ur.RoleId })
            .ToListAsync(cancellationToken);

        var activeAdmins = holders.Select(h => h.UserId).Distinct().ToList();
        if (!activeAdmins.Contains(userId))
        {
            return true; // kişi zaten aktif Admin değil: bu işlem aktif Admin sayısını azaltmaz
        }

        var others = activeAdmins.Count(id => id != userId);
        // Kişi başka bir Admin rolünü koruyorsa (rol kaldırma durumunda) hâlâ Admin'dir.
        var keepsAdmin = removedRoleId is { } removed && holders.Any(h => h.UserId == userId && h.RoleId != removed);
        return others > 0 || keepsAdmin;
    }

    /// <summary>Kullanıcının tüm açık refresh token'larını iptal eder (rol kaldırma/pasifleştirme: yeni access token alınamasın).</summary>
    public static Task<int> RevokeRefreshTokensAsync(KoopAppDbContext db, Guid userId, DateTime now, CancellationToken cancellationToken)
        => db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
}
