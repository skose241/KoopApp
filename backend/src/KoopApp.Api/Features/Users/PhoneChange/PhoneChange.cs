using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Features.Users.CreateStaffAccount;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Api.Infrastructure.Sms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Features.Users.PhoneChange;

/// <summary>Telefon değişikliğini başlatır: YENİ telefona SMS kodu gider (belge, ilke 10).</summary>
public sealed record StartPhoneChangeCommand(Guid UserId, string NewPhoneNumber);

/// <summary>Kod girilince telefon değişir. Aynı yeni numara ve son istenen kod gerekir.</summary>
public sealed record VerifyPhoneChangeCommand(Guid UserId, string NewPhoneNumber, string Code);

/// <param name="ExpiresAtUtc">Kodun geçerlilik sonu.</param>
/// <param name="AccountActivated">Hesap aktive edilmiş mi? true ise doğrulamadan sonra eski telefona bildirim gider ve bekleme başlar.</param>
/// <param name="PasswordResetHoldHours">Aktif hesapta, değişiklikten sonra "PIN'imi unuttum" kodunun gönderilmeyeceği süre (saat); aktive edilmemişse 0.</param>
public sealed record PhoneChangeStarted(DateTime ExpiresAtUtc, bool AccountActivated, int PasswordResetHoldHours);

/// <param name="PasswordResetHoldUntilUtc">Bekleme bitişi; bekleme yoksa (aktive edilmemiş hesap) null.</param>
public sealed record PhoneChangeCompleted(bool OldPhoneNotified, DateTime? PasswordResetHoldUntilUtc);

public sealed class StartPhoneChangeValidator : AbstractValidator<StartPhoneChangeCommand>
{
    public StartPhoneChangeValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().WithMessage("Kullanıcı gerekli.");
        RuleFor(x => x.NewPhoneNumber).PhoneFormat();
    }
}

public sealed class VerifyPhoneChangeValidator : AbstractValidator<VerifyPhoneChangeCommand>
{
    public VerifyPhoneChangeValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().WithMessage("Kullanıcı gerekli.");
        RuleFor(x => x.NewPhoneNumber).PhoneFormat();
        RuleFor(x => x.Code).NotEmpty().WithMessage("Doğrulama kodu gerekli.")
            .Must(v => v is { Length: AuthPolicy.OtpLength } && v.All(char.IsAsciiDigit)).WithMessage($"Doğrulama kodu {AuthPolicy.OtpLength} haneli olmalı.");
    }
}

/// <summary>
/// Telefon değişikliğinin 1. adımı. Giriş OTP'sinin altyapısı ve sınırları yeniden kullanılır (OtpChallenge, 60 sn bekleme, saatte 5,
/// 5 deneme, en son istek geçerli) ama AYRI bir amaçla (<see cref="OtpPurpose.PhoneChange"/>). İsteği yapan YETKİLİ personeldir
/// (kimliği doğrulanmış), bu yüzden giriş akışındaki "numaralandırma" gizliliği gerekmez: sınırlar açık 429 ile bildirilir.
/// </summary>
internal sealed class StartPhoneChangeHandler(
    KoopAppDbContext db,
    IKeyedHasher hasher,
    ISmsSender sms,
    IActingOnBehalfOf onBehalfOf,
    IAuditEvents audit,
    IOptions<PhoneChangeOptions> options,
    TimeProvider time) : ICommandHandler<StartPhoneChangeCommand, UserResult<PhoneChangeStarted>>
{
    public async Task<UserResult<PhoneChangeStarted>> HandleAsync(StartPhoneChangeCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == command.UserId, cancellationToken);
        if (user is null)
        {
            return UserResult<PhoneChangeStarted>.Fail(UserFailure.UserNotFound);
        }

        if (user.NationalIdHash is null)
        {
            return UserResult<PhoneChangeStarted>.Fail(UserFailure.NoNationalId); // OTP satırı TC özetine bağlanır
        }

        var newPhone = AuthInputRules.NormalizePhone(command.NewPhoneNumber);
        if (newPhone == user.PhoneNumber)
        {
            return UserResult<PhoneChangeStarted>.Fail(UserFailure.PhoneUnchanged);
        }

        // Telefon tek hesaba aittir (belge, ilke 10): başka kullanıcıda ya da başka üyede olan numaraya kod bile gönderilmez.
        if (await CreateStaffAccountHandler.PhoneInUseAsync(db, newPhone, user.Id, cancellationToken))
        {
            return UserResult<PhoneChangeStarted>.Fail(UserFailure.PhoneInUse);
        }

        // Sınırlar giriş OTP'siyle aynı (AuthPolicy): (kişi, yeni telefon) çifti başına 60 sn bekleme ve saatte 5; telefon başına saatte 5 SMS.
        var phoneHash = hasher.Compute("phone", newPhone);
        var windowStart = now - AuthPolicy.OtpHourlyWindow;
        var byPair = await db.OtpChallenges.AsNoTracking()
            .Where(c => c.Purpose == OtpPurpose.PhoneChange && c.NationalIdHash == user.NationalIdHash && c.PhoneHash == phoneHash && c.CreatedAtUtc >= windowStart)
            .Select(c => c.CreatedAtUtc).ToListAsync(cancellationToken);
        if (byPair.Count > 0)
        {
            var wait = byPair.Max() + AuthPolicy.OtpResendCooldown - now;
            if (wait > TimeSpan.Zero)
            {
                return UserResult<PhoneChangeStarted>.Fail(UserFailure.OtpCooldown, wait);
            }
        }

        var sentToPhone = await db.OtpChallenges.AsNoTracking()
            .CountAsync(c => c.PhoneHash == phoneHash && c.UserId != null && c.CreatedAtUtc >= windowStart, cancellationToken);
        if (byPair.Count >= AuthPolicy.MaxOtpRequestsPerHour || sentToPhone >= AuthPolicy.MaxOtpRequestsPerHour)
        {
            var wait = byPair.Count > 0 ? byPair.Min() + AuthPolicy.OtpHourlyWindow - now : AuthPolicy.OtpResendCooldown;
            return UserResult<PhoneChangeStarted>.Fail(UserFailure.RateLimited, wait > TimeSpan.Zero ? wait : AuthPolicy.OtpResendCooldown);
        }

        var challengeId = Guid.CreateVersion7();
        var code = OtpChallenge.GenerateCode();
        var expires = now + AuthPolicy.OtpLifetime;
        db.OtpChallenges.Add(new OtpChallenge
        {
            Id = challengeId,
            Purpose = OtpPurpose.PhoneChange,
            NationalIdHash = user.NationalIdHash,
            PhoneHash = phoneHash,
            UserId = user.Id,
            CodeHash = OtpChallenge.HashCode(hasher, challengeId, code),
            CreatedAtUtc = now,
            ExpiresAtUtc = expires,
        });

        var activated = user.AccountStatus != AccountStatus.PendingActivation;
        onBehalfOf.SetOnBehalfOf(user.Id); // audit: kim (personel) hangi kişi adına
        // Telefon değeri audit'e YAZILMAZ (KVKK); yalnızca "başlatıldı" ve hesabın durumu.
        audit.Record(db, AuditActions.PhoneChangeStarted, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical,
            new { AccountActivated = activated });
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await sms.SendAsync(newPhone, SmsTexts.PhoneChangeCode(code), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Giriş OTP'sinden farklı: isteği yapan yetkili personeldir, hata gizlenmez (aksi halde kod gelmeyen telefonu bekler).
            return UserResult<PhoneChangeStarted>.Fail(UserFailure.SmsUnavailable);
        }

        return UserResult<PhoneChangeStarted>.Ok(
            new PhoneChangeStarted(expires, activated, activated ? (int)options.Value.PasswordResetHold.TotalHours : 0));
    }
}

/// <summary>
/// Telefon değişikliğinin 2. adımı: kod doğruysa telefon (kullanıcı ve varsa üye kaydında) değişir.
///  * Aktive edilmiş hesap: eski telefona bilgilendirme SMS'i gider; <c>PasswordResetBlockedUntilUtc</c> = şimdi + 72 saat
///    (yeni telefonla "PIN'imi unuttum" kodu gönderilmez; mevcut PIN çalışır).
///  * Aktive edilmemiş hesap: değişiklik hemen geçerlidir; bekleme ve eski telefona SMS yoktur.
/// Eski telefona gönderilmiş, henüz kullanılmamış ilk giriş/PIN sıfırlama kodları ve şifre belirleme jetonları iptal edilir.
/// </summary>
internal sealed class VerifyPhoneChangeHandler(
    KoopAppDbContext db,
    IKeyedHasher hasher,
    ISmsSender sms,
    IActingOnBehalfOf onBehalfOf,
    IAuditEvents audit,
    IOptions<PhoneChangeOptions> options,
    TimeProvider time,
    ILogger<VerifyPhoneChangeHandler> logger) : ICommandHandler<VerifyPhoneChangeCommand, UserResult<PhoneChangeCompleted>>
{
    public async Task<UserResult<PhoneChangeCompleted>> HandleAsync(VerifyPhoneChangeCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == command.UserId, cancellationToken);
        if (user is null)
        {
            return UserResult<PhoneChangeCompleted>.Fail(UserFailure.UserNotFound);
        }

        if (user.NationalIdHash is null)
        {
            return UserResult<PhoneChangeCompleted>.Fail(UserFailure.NoNationalId);
        }

        var newPhone = AuthInputRules.NormalizePhone(command.NewPhoneNumber);
        var phoneHash = hasher.Compute("phone", newPhone);

        // Yalnızca EN SON istek geçerlidir (giriş OTP'siyle aynı kural).
        var challenge = await db.OtpChallenges.AsNoTracking()
            .Where(c => c.Purpose == OtpPurpose.PhoneChange && c.NationalIdHash == user.NationalIdHash && c.PhoneHash == phoneHash)
            .OrderByDescending(c => c.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        if (challenge is null || challenge.UserId != user.Id)
        {
            return UserResult<PhoneChangeCompleted>.Fail(UserFailure.InvalidCode);
        }

        switch (challenge.Check(command.Code, now, hasher))
        {
            case OtpVerificationOutcome.WrongCode:
                await OtpAtomicOperations.RegisterWrongAttemptAsync(db, challenge.Id, now, cancellationToken);
                return UserResult<PhoneChangeCompleted>.Fail(UserFailure.InvalidCode);
            case OtpVerificationOutcome.Verified:
                break;
            default:
                return UserResult<PhoneChangeCompleted>.Fail(UserFailure.InvalidCode);
        }

        // Telefon bu arada başka birine geçmiş olabilir; değişiklik hâlâ anlamlı mı?
        if (newPhone == user.PhoneNumber)
        {
            return UserResult<PhoneChangeCompleted>.Fail(UserFailure.PhoneUnchanged);
        }

        if (await CreateStaffAccountHandler.PhoneInUseAsync(db, newPhone, user.Id, cancellationToken))
        {
            return UserResult<PhoneChangeCompleted>.Fail(UserFailure.PhoneInUse);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Kodu atomik tüket: aynı kodla eşzamanlı iki istekten yalnızca biri devam eder.
        if (await OtpAtomicOperations.ConsumeAsync(db, challenge.Id, now, cancellationToken) != 1)
        {
            return UserResult<PhoneChangeCompleted>.Fail(UserFailure.InvalidCode);
        }

        var oldPhone = user.PhoneNumber;
        var activated = user.AccountStatus != AccountStatus.PendingActivation;
        DateTime? holdUntil = null;
        var hold = options.Value.PasswordResetHold;
        if (activated && hold > TimeSpan.Zero)
        {
            holdUntil = now + hold;
        }

        user.PhoneNumber = newPhone;
        user.PasswordResetBlockedUntilUtc = holdUntil; // aktive edilmemişte null (bekleme yok)
        var member = await db.Members.SingleOrDefaultAsync(m => m.UserId == user.Id, cancellationToken);
        if (member is not null)
        {
            member.PhoneNumber = newPhone; // üye kaydı ve hesap telefonu hep aynı kalır
        }

        // Eski telefona/önceki duruma bağlı, kullanılmamış giriş kodları ve şifre belirleme jetonları geçersiz olur.
        await RawSql.ExecuteAsync(db, """
            UPDATE "OtpChallenges"
            SET "ConsumedAtUtc" = COALESCE("ConsumedAtUtc", @now),
                "SetupTokenUsedAtUtc" = CASE WHEN "SetupTokenHash" IS NOT NULL AND "SetupTokenUsedAtUtc" IS NULL THEN @now ELSE "SetupTokenUsedAtUtc" END
            WHERE "NationalIdHash" = @hash AND "Purpose" IN ('Activation', 'PasswordReset')
              AND ("ConsumedAtUtc" IS NULL OR ("SetupTokenHash" IS NOT NULL AND "SetupTokenUsedAtUtc" IS NULL))
            RETURNING 1
            """, cancellationToken, ("now", now), ("hash", user.NationalIdHash));

        onBehalfOf.SetOnBehalfOf(user.Id);
        // KVKK: eski/yeni numara yazılmaz; interceptor da Users/Members telefon alanlarını "<değişti>" olarak yazar.
        audit.Record(db, AuditActions.PhoneChanged, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical,
            new { AccountActivated = activated, PasswordResetHoldUntilUtc = holdUntil });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return UserResult<PhoneChangeCompleted>.Fail(UserFailure.PhoneInUse); // yarış: numara aynı anda başkasına yazıldı
        }

        await transaction.CommitAsync(cancellationToken);

        var notified = false;
        if (activated && !string.IsNullOrEmpty(oldPhone))
        {
            try
            {
                await sms.SendAsync(oldPhone, SmsTexts.PhoneChangedNotice, cancellationToken);
                notified = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Değişiklik zaten yapıldı; bildirim hatası geri almaz ama GÖRÜNÜR olsun (telefon/mesaj loga yazılmaz).
                logger.LogError(ex, "Eski telefona bilgilendirme SMS'i gönderilemedi. UserId={UserId}", user.Id);
            }
        }

        return UserResult<PhoneChangeCompleted>.Ok(new PhoneChangeCompleted(notified, holdUntil));
    }
}
