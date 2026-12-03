using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KoopApp.Api.Features.Auth;

/// <summary>
/// (TC özeti, IP özeti) çifti başına hatalı giriş sayacı ve kilit. Hesap VAR OLSUN YA DA OLMASIN aynı şekilde tutulur.
/// </summary>
// KARAR: Kilit kullanıcı kaydına (Identity lockout) değil TC özetine (+IP'ye) bağlıdır. Neden: kilit yalnızca kayıtlı hesaplarda
// oluşursa, "5 yanlış denemeden sonra 429 alan TC kayıtlıdır" diye kullanıcı numaralandırması yapılabilir. Kayıtsız TC'ler de aynı
// sayaca/kilide tabi olduğundan yanıtlar (kod + gövde) var olan ve olmayan TC için birebir aynıdır.
// KARAR: Çift kilidi IP'yi de içerir. Neden: yalnızca TC'ye bağlı kilitte TC'yi bilen herkes uzaktan 5 yanlış PIN girip gerçek
// kullanıcıyı kilitleyebilirdi. Başka IP'den gelen saldırgan yalnızca KENDİ (TC, IP) çiftini kilitler.
public class LoginThrottle
{
    public string NationalIdHash { get; init; } = string.Empty;

    /// <summary>İstemci IP'sinin anahtarlı özeti (ham IP saklanmaz: kişisel veri).</summary>
    public string IpHash { get; init; } = string.Empty;

    public int FailedCount { get; set; }

    /// <summary>Dolu ve ileride ise kilitli.</summary>
    public DateTime? LockedUntilUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>
/// TC başına, IP'den bağımsız geniş sayaç: çok sayıda IP'den dağıtık PIN tahminini durdurur ve "ardışık kilit" kuralının
/// sayım kaynağıdır (tek IP bunu tetikleyemez; bkz. <see cref="AuthPolicy.MaxFailedPasswordAttemptsPerNationalId"/>).
/// </summary>
public class LoginNationalIdThrottle
{
    public string NationalIdHash { get; init; } = string.Empty;

    public int FailedCount { get; set; }

    /// <summary>Sayım penceresinin başlangıcı (<see cref="AuthPolicy.NationalIdFailureWindow"/> sonra sayaç sıfırlanır).</summary>
    public DateTime WindowStartUtc { get; set; }

    public DateTime? LockedUntilUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class LoginThrottleConfiguration : IEntityTypeConfiguration<LoginThrottle>
{
    public void Configure(EntityTypeBuilder<LoginThrottle> builder)
    {
        builder.ToTable("LoginThrottles");
        builder.HasKey(t => new { t.NationalIdHash, t.IpHash });
        builder.Property(t => t.NationalIdHash).HasMaxLength(64).ValueGeneratedNever();
        builder.Property(t => t.IpHash).HasMaxLength(64).ValueGeneratedNever();
    }
}

public sealed class LoginNationalIdThrottleConfiguration : IEntityTypeConfiguration<LoginNationalIdThrottle>
{
    public void Configure(EntityTypeBuilder<LoginNationalIdThrottle> builder)
    {
        builder.ToTable("LoginNationalIdThrottles");
        builder.HasKey(t => t.NationalIdHash);
        builder.Property(t => t.NationalIdHash).HasMaxLength(64).ValueGeneratedNever();
    }
}

/// <param name="LockedUntilUtc">(TC, IP) çiftinin ya da TC'nin kilidi; ikisi de varsa daha geç biten. Kilitli değilse null.</param>
/// <param name="NationalIdJustLocked">TC başına geniş sınırı AŞAN tek çağrı true alır (ardışık kilit sayacı yalnızca bunda artar).</param>
public readonly record struct ThrottleState(DateTime? LockedUntilUtc, bool NationalIdJustLocked);

public interface ILoginThrottle
{
    /// <summary>(TC, IP) çifti ya da TC kilitliyse en geç biten kilidin bitişi, değilse null.</summary>
    Task<DateTime?> GetLockedUntilAsync(string nationalIdHash, string ipHash, DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Hatalı denemeyi ATOMİK sayar (her sayaç tek SQL). Çift sayacı her zaman artar; TC sayacı yalnızca çift sayacı bu
    /// denemeyi gerçekten saydıysa artar (çift zaten kilitliyken yarışan istekler TC sınırını şişirip tek IP'den tetikleyemesin).
    /// </summary>
    Task<ThrottleState> RegisterFailureAsync(string nationalIdHash, string ipHash, DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>Başarılı giriş: yalnızca o (TC, IP) çiftinin sayacını siler. TC geniş sayacı SİLİNMEZ (saldırı sayımı korunur).</summary>
    Task ResetPairAsync(string nationalIdHash, string ipHash, CancellationToken cancellationToken);

    /// <summary>OTP ile kimlik kanıtlandı (PIN sıfırlama): TC'nin tüm çift sayaçları ve geniş sayacı silinir.</summary>
    Task ResetAllAsync(string nationalIdHash, CancellationToken cancellationToken);
}

public sealed class LoginThrottleService(KoopAppDbContext db) : ILoginThrottle
{
    public async Task<DateTime?> GetLockedUntilAsync(string nationalIdHash, string ipHash, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var pair = await db.LoginThrottles.AsNoTracking()
            .Where(t => t.NationalIdHash == nationalIdHash && t.IpHash == ipHash)
            .Select(t => t.LockedUntilUtc)
            .SingleOrDefaultAsync(cancellationToken);
        var wide = await db.LoginNationalIdThrottles.AsNoTracking()
            .Where(t => t.NationalIdHash == nationalIdHash)
            .Select(t => t.LockedUntilUtc)
            .SingleOrDefaultAsync(cancellationToken);
        return Latest(pair, wide, nowUtc);
    }

    public async Task<ThrottleState> RegisterFailureAsync(string nationalIdHash, string ipHash, DateTime nowUtc, CancellationToken cancellationToken)
    {
        // Sayaç sözleşmesi: kilitliyken gelen her deneme sayacı eşiğin 1 üstüne (max+1) çıkarır ve orada tutar; böylece sayacı TAM eşiğe
        // getiren (ve kilidi koyan) çağrı tek olur ve "kilitleyen" kararı zamana değil sayaca dayanır.
        var pairLockUntil = nowUtc + AuthPolicy.LockoutDuration;

        // Tek ifade: satır kilidi altında artır + eşiğe ulaşıldıysa kilidi koy. Süresi dolmuş kilit sayacı 1'den yeniden başlatır.
        // Zaten (hâlâ) kilitliyken sayaç ve kilit değişmez; böylece "kilitleyen" çağrı yalnızca bir tanedir.
        const string pairSql = """
            INSERT INTO "LoginThrottles" AS t ("NationalIdHash", "IpHash", "FailedCount", "LockedUntilUtc", "UpdatedAtUtc")
            VALUES (@hash, @ip, 1, NULL, @now)
            ON CONFLICT ("NationalIdHash", "IpHash") DO UPDATE SET
              "FailedCount" = CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" <= @now THEN 1
                                   WHEN t."LockedUntilUtc" IS NOT NULL THEN LEAST(t."FailedCount" + 1, @max + 1)
                                   ELSE t."FailedCount" + 1 END,
              "LockedUntilUtc" = CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" > @now THEN t."LockedUntilUtc"
                                      WHEN (CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" <= @now THEN 1
                                                 ELSE t."FailedCount" + 1 END) >= @max THEN @lockUntil
                                      ELSE NULL END,
              "UpdatedAtUtc" = @now
            RETURNING "LockedUntilUtc", "FailedCount"
            """;

        var pairRows = await RawSql.QueryAsync(db, pairSql,
            r => (Until: r.IsDBNull(0) ? (DateTime?)null : DateTime.SpecifyKind(r.GetDateTime(0), DateTimeKind.Utc), Count: r.GetInt32(1)),
            cancellationToken,
            ("hash", nationalIdHash), ("ip", ipHash), ("now", nowUtc), ("max", AuthPolicy.MaxFailedPasswordAttempts), ("lockUntil", pairLockUntil));

        var (pairUntil, pairCount) = pairRows.Single();
        var pairLocked = pairUntil is { } pu && pu > nowUtc;
        // Kilitleyen çağrıyı SAYAÇ belirler (zaman damgası eşitliği değil): eşiğe tam ulaştıran artış tek bir çağrıdır.
        var pairJustLocked = pairLocked && pairCount == AuthPolicy.MaxFailedPasswordAttempts;
        // Çift sayacı bu denemeyi saydı mı: kilitli değilse (artış oldu) ya da bu çağrı kilitlediyse. Başkası kilitlemişse bu istek yarıştı.
        var counted = !pairLocked || pairJustLocked;
        if (!counted)
        {
            return new ThrottleState(pairUntil, false);
        }

        var wideLockUntil = nowUtc + AuthPolicy.NationalIdLockoutDuration;
        var windowCutoff = nowUtc - AuthPolicy.NationalIdFailureWindow;

        // Aynı kalıp: yeni pencere (süresi dolmuş pencere ya da dolmuş kilit) sayacı 1'den başlatır; kilitliyken değişmez.
        const string wideSql = """
            INSERT INTO "LoginNationalIdThrottles" AS t ("NationalIdHash", "FailedCount", "WindowStartUtc", "LockedUntilUtc", "UpdatedAtUtc")
            VALUES (@hash, 1, @now, NULL, @now)
            ON CONFLICT ("NationalIdHash") DO UPDATE SET
              "FailedCount" = CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" > @now THEN LEAST(t."FailedCount" + 1, @max + 1)
                                   WHEN t."LockedUntilUtc" IS NOT NULL OR t."WindowStartUtc" <= @cutoff THEN 1
                                   ELSE t."FailedCount" + 1 END,
              "WindowStartUtc" = CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" > @now THEN t."WindowStartUtc"
                                      WHEN t."LockedUntilUtc" IS NOT NULL OR t."WindowStartUtc" <= @cutoff THEN @now
                                      ELSE t."WindowStartUtc" END,
              "LockedUntilUtc" = CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" > @now THEN t."LockedUntilUtc"
                                      WHEN (CASE WHEN t."LockedUntilUtc" IS NOT NULL OR t."WindowStartUtc" <= @cutoff THEN 1
                                                 ELSE t."FailedCount" + 1 END) >= @max THEN @lockUntil
                                      ELSE NULL END,
              "UpdatedAtUtc" = @now
            RETURNING "LockedUntilUtc", "FailedCount"
            """;

        var wideRows = await RawSql.QueryAsync(db, wideSql,
            r => (Until: r.IsDBNull(0) ? (DateTime?)null : DateTime.SpecifyKind(r.GetDateTime(0), DateTimeKind.Utc), Count: r.GetInt32(1)),
            cancellationToken,
            ("hash", nationalIdHash), ("now", nowUtc), ("cutoff", windowCutoff),
            ("max", AuthPolicy.MaxFailedPasswordAttemptsPerNationalId), ("lockUntil", wideLockUntil));

        var (wideUntil, wideCount) = wideRows.Single();
        var wideLocked = wideUntil is { } wu && wu > nowUtc;
        return new ThrottleState(Latest(pairLocked ? pairUntil : null, wideLocked ? wideUntil : null, nowUtc), wideLocked && wideCount == AuthPolicy.MaxFailedPasswordAttemptsPerNationalId);
    }

    public Task ResetPairAsync(string nationalIdHash, string ipHash, CancellationToken cancellationToken)
        => db.LoginThrottles.Where(t => t.NationalIdHash == nationalIdHash && t.IpHash == ipHash).ExecuteDeleteAsync(cancellationToken);

    public async Task ResetAllAsync(string nationalIdHash, CancellationToken cancellationToken)
    {
        await db.LoginThrottles.Where(t => t.NationalIdHash == nationalIdHash).ExecuteDeleteAsync(cancellationToken);
        await db.LoginNationalIdThrottles.Where(t => t.NationalIdHash == nationalIdHash).ExecuteDeleteAsync(cancellationToken);
    }

    private static DateTime? Latest(DateTime? a, DateTime? b, DateTime nowUtc)
    {
        var aLocked = a is { } x && x > nowUtc;
        var bLocked = b is { } y && y > nowUtc;
        return (aLocked, bLocked) switch
        {
            (true, true) => a > b ? a : b,
            (true, false) => a,
            (false, true) => b,
            _ => null,
        };
    }
}
