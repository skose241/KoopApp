using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Auth;

public sealed record VerifyOtpCommand(OtpPurpose Purpose, string NationalId, string PhoneNumber, string Code);

public sealed class VerifyOtpValidator : AbstractValidator<VerifyOtpCommand>
{
    public VerifyOtpValidator()
    {
        RuleFor(x => x.NationalId).NationalIdFormat();
        RuleFor(x => x.PhoneNumber).PhoneFormat();
        RuleFor(x => x.Code).NotEmpty().WithMessage("Doğrulama kodu gerekli.")
            .Must(v => v is { Length: AuthPolicy.OtpLength } && v.All(char.IsAsciiDigit)).WithMessage($"Doğrulama kodu {AuthPolicy.OtpLength} haneli olmalı.");
    }
}

/// <summary>OTP'yi doğrular; doğruysa kısa ömürlü, tek kullanımlık şifre belirleme jetonu verir.</summary>
// Yanlış deneme sayacı ve "kod tüketildi" işareti TEK SQL ile veritabanında güncellenir: 20 paralel yanlış deneme de tam 20 kez
// sayılır (5. denemede kod geçersiz olur) ve hiçbiri eşzamanlılık istisnasıyla (500) düşmez.
internal sealed class VerifyOtpHandler(
    KoopAppDbContext db, INationalIdProtector protector, IKeyedHasher hasher, TimeProvider time)
    : ICommandHandler<VerifyOtpCommand, AuthResult<PasswordSetupTokenResponse>>
{
    public async Task<AuthResult<PasswordSetupTokenResponse>> HandleAsync(VerifyOtpCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var nationalIdHash = protector.ComputeLookupHash(command.NationalId);
        var phoneHash = hasher.Compute("phone", AuthInputRules.NormalizePhone(command.PhoneNumber));
        var invalid = AuthResult<PasswordSetupTokenResponse>.Fail(AuthFailure.InvalidCode);

        // Yalnızca EN SON istek geçerlidir: yeniden gönderilince eski kod kendiliğinden düşer.
        var challenge = await db.OtpChallenges.AsNoTracking()
            .Where(c => c.Purpose == command.Purpose && c.NationalIdHash == nationalIdHash && c.PhoneHash == phoneHash)
            .OrderByDescending(c => c.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        // Hata nedeni (yanlış kod/süre/eşleşme yok/deneme bitti) istemciye AYRIŞTIRILMAZ: hepsi aynı "InvalidCode".
        if (challenge is null)
        {
            return invalid;
        }

        switch (challenge.Check(command.Code, now, hasher))
        {
            case OtpVerificationOutcome.WrongCode:
                // Atomik: sayaç +1; 5'e ulaşırsa aynı ifadede kod tüketilir. Zaten tüketilmişse (0 satır) hiçbir şey olmaz.
                await RawSql.ExecuteAsync(db, """
                    UPDATE "OtpChallenges"
                    SET "FailedAttempts" = "FailedAttempts" + 1,
                        "ConsumedAtUtc" = CASE WHEN "FailedAttempts" + 1 >= @max THEN @now ELSE "ConsumedAtUtc" END
                    WHERE "Id" = @id AND "ConsumedAtUtc" IS NULL
                    RETURNING 1
                    """, cancellationToken, ("id", challenge.Id), ("now", now), ("max", AuthPolicy.MaxOtpAttempts));
                return invalid;

            case OtpVerificationOutcome.Verified:
                break;

            default:
                return invalid;
        }

        // Doğru kod: koşullu ve atomik "talep et". Aynı kodu eşzamanlı iki istek gönderirse yalnızca biri satırı güncelleyebilir;
        // ayrıca paralel yanlış denemelerle 5 hakkı biten kod burada da (FailedAttempts < max) reddedilir.
        var setupToken = RefreshToken.GenerateToken();
        var expires = now + AuthPolicy.PasswordSetupTokenLifetime;
        var claimed = await RawSql.ExecuteAsync(db, """
            UPDATE "OtpChallenges"
            SET "ConsumedAtUtc" = @now, "SetupTokenHash" = @tokenHash, "SetupTokenExpiresAtUtc" = @expires
            WHERE "Id" = @id AND "ConsumedAtUtc" IS NULL AND "ExpiresAtUtc" > @now AND "FailedAttempts" < @max
            RETURNING 1
            """, cancellationToken,
            ("id", challenge.Id), ("now", now), ("tokenHash", RefreshToken.Hash(setupToken)), ("expires", expires), ("max", AuthPolicy.MaxOtpAttempts));

        return claimed == 1
            ? AuthResult<PasswordSetupTokenResponse>.Ok(new PasswordSetupTokenResponse(setupToken, expires))
            : invalid;
    }
}
