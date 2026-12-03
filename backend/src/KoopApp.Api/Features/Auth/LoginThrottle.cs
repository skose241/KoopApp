using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KoopApp.Api.Features.Auth;

/// <summary>
/// TC özeti başına hatalı giriş sayacı ve kilit. Hesap VAR OLSUN YA DA OLMASIN aynı şekilde tutulur.
/// </summary>
// KARAR: Kilit, kullanıcı kaydına (Identity lockout) değil TC özetine bağlıdır. Neden: kilit yalnızca kayıtlı hesaplarda
// oluşursa, "5 yanlış denemeden sonra 429 alan TC kayıtlıdır" diye kullanıcı numaralandırması yapılabilir. Kayıtsız TC'ler de aynı
// sayaca/kilide tabi olduğundan yanıtlar (kod + gövde) var olan ve olmayan TC için birebir aynıdır.
public class LoginThrottle
{
    public string NationalIdHash { get; init; } = string.Empty;

    public int FailedCount { get; set; }

    /// <summary>Dolu ve ileride ise kilitli.</summary>
    public DateTime? LockedUntilUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class LoginThrottleConfiguration : IEntityTypeConfiguration<LoginThrottle>
{
    public void Configure(EntityTypeBuilder<LoginThrottle> builder)
    {
        builder.ToTable("LoginThrottles");
        builder.HasKey(t => t.NationalIdHash);
        builder.Property(t => t.NationalIdHash).HasMaxLength(64).ValueGeneratedNever();
    }
}

public readonly record struct ThrottleState(int FailedCount, DateTime? LockedUntilUtc, bool JustLocked);

public interface ILoginThrottle
{
    /// <summary>Kilitliyse kilidin bitiş zamanı, değilse null.</summary>
    Task<DateTime?> GetLockedUntilAsync(string nationalIdHash, DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>Hatalı denemeyi ATOMİK sayar (tek SQL); eşiğe ulaşan TEK çağrı JustLocked=true alır.</summary>
    Task<ThrottleState> RegisterFailureAsync(string nationalIdHash, DateTime nowUtc, CancellationToken cancellationToken);

    Task ResetAsync(string nationalIdHash, CancellationToken cancellationToken);
}

public sealed class LoginThrottleService(KoopAppDbContext db) : ILoginThrottle
{
    public async Task<DateTime?> GetLockedUntilAsync(string nationalIdHash, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var lockedUntil = await db.LoginThrottles.AsNoTracking()
            .Where(t => t.NationalIdHash == nationalIdHash)
            .Select(t => t.LockedUntilUtc)
            .SingleOrDefaultAsync(cancellationToken);
        return lockedUntil is { } until && until > nowUtc ? until : null;
    }

    public async Task<ThrottleState> RegisterFailureAsync(string nationalIdHash, DateTime nowUtc, CancellationToken cancellationToken)
    {
        // PostgreSQL zaman damgası mikrosaniye hassasiyetindedir; "bu çağrı mı kilitledi" karşılaştırması için aynı hassasiyete indirgenir.
        var lockUntil = nowUtc + AuthPolicy.LockoutDuration;
        lockUntil = new DateTime(lockUntil.Ticks - (lockUntil.Ticks % 10), DateTimeKind.Utc);

        // Tek ifade: satır kilidi altında artır + eşiğe ulaşıldıysa kilidi koy. Süresi dolmuş kilit sayacı 1'den yeniden başlatır.
        // Zaten (hâlâ) kilitliyken sayaç ve kilit değişmez; böylece "kilitleyen" çağrı yalnızca bir tanedir.
        const string sql = """
            INSERT INTO "LoginThrottles" AS t ("NationalIdHash", "FailedCount", "LockedUntilUtc", "UpdatedAtUtc")
            VALUES (@hash, 1, NULL, @now)
            ON CONFLICT ("NationalIdHash") DO UPDATE SET
              "FailedCount" = CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" <= @now THEN 1
                                   WHEN t."LockedUntilUtc" IS NOT NULL THEN t."FailedCount"
                                   ELSE t."FailedCount" + 1 END,
              "LockedUntilUtc" = CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" > @now THEN t."LockedUntilUtc"
                                      WHEN (CASE WHEN t."LockedUntilUtc" IS NOT NULL AND t."LockedUntilUtc" <= @now THEN 1
                                                 ELSE t."FailedCount" + 1 END) >= @max THEN @lockUntil
                                      ELSE NULL END,
              "UpdatedAtUtc" = @now
            RETURNING "FailedCount", "LockedUntilUtc"
            """;

        var rows = await RawSql.QueryAsync(db, sql,
            r => (Count: r.GetInt32(0), Until: r.IsDBNull(1) ? (DateTime?)null : DateTime.SpecifyKind(r.GetDateTime(1), DateTimeKind.Utc)),
            cancellationToken,
            ("hash", nationalIdHash), ("now", nowUtc), ("max", AuthPolicy.MaxFailedPasswordAttempts), ("lockUntil", lockUntil));

        var (count, until) = rows.Single();
        var locked = until is { } u && u > nowUtc;
        return new ThrottleState(count, locked ? until : null, locked && until == lockUntil);
    }

    public Task ResetAsync(string nationalIdHash, CancellationToken cancellationToken)
        => db.LoginThrottles.Where(t => t.NationalIdHash == nationalIdHash).ExecuteDeleteAsync(cancellationToken);
}
