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
internal sealed class VerifyOtpHandler(
    KoopAppDbContext db, INationalIdProtector protector, IKeyedHasher hasher, TimeProvider time)
    : ICommandHandler<VerifyOtpCommand, AuthResult<PasswordSetupTokenResponse>>
{
    public async Task<AuthResult<PasswordSetupTokenResponse>> HandleAsync(VerifyOtpCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var nationalIdHash = protector.ComputeLookupHash(command.NationalId);
        var phoneHash = hasher.Compute("phone", AuthInputRules.NormalizePhone(command.PhoneNumber));

        // Yalnızca EN SON istek geçerlidir: yeniden gönderilince eski kod kendiliğinden düşer.
        var challenge = await db.OtpChallenges
            .Where(c => c.Purpose == command.Purpose && c.NationalIdHash == nationalIdHash && c.PhoneHash == phoneHash)
            .OrderByDescending(c => c.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        // Hata nedeni (yanlış kod/süre/eşleşme yok/deneme bitti) istemciye AYRIŞTIRILMAZ: hepsi aynı "InvalidCode".
        if (challenge is null)
        {
            return AuthResult<PasswordSetupTokenResponse>.Fail(AuthFailure.InvalidCode);
        }

        var outcome = challenge.Verify(command.Code, now, hasher);
        if (outcome != OtpVerificationOutcome.Verified)
        {
            if (outcome is OtpVerificationOutcome.WrongCode or OtpVerificationOutcome.AttemptsExhausted)
            {
                await TrySaveAsync(cancellationToken); // deneme sayacı kalıcı olmalı
            }

            return AuthResult<PasswordSetupTokenResponse>.Fail(AuthFailure.InvalidCode);
        }

        var setupToken = RefreshToken.GenerateToken();
        challenge.SetupTokenHash = RefreshToken.Hash(setupToken);
        challenge.SetupTokenExpiresAtUtc = now + AuthPolicy.PasswordSetupTokenLifetime;

        // Aynı OTP'yi eşzamanlı iki istekle doğrulamaya çalışmak: xmin eşzamanlılık denetimiyle yalnızca biri yazabilir.
        if (!await TrySaveAsync(cancellationToken))
        {
            return AuthResult<PasswordSetupTokenResponse>.Fail(AuthFailure.InvalidCode);
        }

        return AuthResult<PasswordSetupTokenResponse>.Ok(new PasswordSetupTokenResponse(setupToken, challenge.SetupTokenExpiresAtUtc.Value));
    }

    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Yarışı kaybeden istek başarısız sayılır; kazanan zaten sayacı/durumu yazdı.
            return false;
        }
    }
}
