using KoopApp.Api.Infrastructure.Persistence;

namespace KoopApp.Api.Features.Auth;

/// <summary>
/// OTP satırının paylaşılan, ATOMİK (tek SQL) işlemleri. Giriş akışı (VerifyOtp) ve telefon değişikliği akışı aynı sınırları kullanır:
/// 5 yanlış denemede kod tüketilir, paralel yanlış denemeler sayaçta kaybolmaz.
/// </summary>
internal static class OtpAtomicOperations
{
    /// <summary>Yanlış deneme: sayaç +1; sınıra ulaşırsa aynı ifadede kod tüketilir. Zaten tüketilmişse hiçbir şey olmaz.</summary>
    public static Task<int> RegisterWrongAttemptAsync(KoopAppDbContext db, Guid challengeId, DateTime now, CancellationToken cancellationToken)
        => RawSql.ExecuteAsync(db, """
            UPDATE "OtpChallenges"
            SET "FailedAttempts" = "FailedAttempts" + 1,
                "ConsumedAtUtc" = CASE WHEN "FailedAttempts" + 1 >= @max THEN @now ELSE "ConsumedAtUtc" END
            WHERE "Id" = @id AND "ConsumedAtUtc" IS NULL
            RETURNING 1
            """, cancellationToken, ("id", challengeId), ("now", now), ("max", AuthPolicy.MaxOtpAttempts));

    /// <summary>
    /// Doğru kodu "tüket" (tek kullanımlık). Eşzamanlı iki istekten yalnızca biri 1 döndürür; ayrıca paralel yanlış denemelerle
    /// hakkı biten kod da reddedilir (0).
    /// </summary>
    public static Task<int> ConsumeAsync(KoopAppDbContext db, Guid challengeId, DateTime now, CancellationToken cancellationToken)
        => RawSql.ExecuteAsync(db, """
            UPDATE "OtpChallenges"
            SET "ConsumedAtUtc" = @now
            WHERE "Id" = @id AND "ConsumedAtUtc" IS NULL AND "ExpiresAtUtc" > @now AND "FailedAttempts" < @max
            RETURNING 1
            """, cancellationToken, ("id", challengeId), ("now", now), ("max", AuthPolicy.MaxOtpAttempts));
}
