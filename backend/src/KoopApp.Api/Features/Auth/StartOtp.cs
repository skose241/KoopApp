using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Api.Infrastructure.Sms;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Auth;

/// <summary>Aktivasyon (ilk giriş) ya da şifremi unuttum için OTP başlatır.</summary>
public sealed record StartOtpCommand(OtpPurpose Purpose, string NationalId, string PhoneNumber);

public sealed class StartOtpValidator : AbstractValidator<StartOtpCommand>
{
    public StartOtpValidator()
    {
        RuleFor(x => x.NationalId).NationalIdFormat();
        RuleFor(x => x.PhoneNumber).PhoneFormat();
    }
}

/// <summary>Başarılıysa Value = true. Hesap eşleşse de eşleşmese de sonuç AYNIDIR.</summary>
internal sealed class StartOtpHandler(
    KoopAppDbContext db,
    INationalIdProtector protector,
    IKeyedHasher hasher,
    ISmsSender sms,
    TimeProvider time,
    ILogger<StartOtpHandler> logger) : ICommandHandler<StartOtpCommand, AuthResult<bool>>
{
    public async Task<AuthResult<bool>> HandleAsync(StartOtpCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var phone = AuthInputRules.NormalizePhone(command.PhoneNumber);
        var nationalIdHash = protector.ComputeLookupHash(command.NationalId);
        var phoneHash = hasher.Compute("phone", phone);

        // --- Hız sınırları: eşleşme olsun olmasın AYNI sayaçlar (aksi halde 429 hesabın varlığını ele verir). ---
        // KARAR: bekleme (60 sn) ve saatlik sınır (5) (TC, telefon) ÇİFTİ başına sayılır, TC başına değil. Neden: TC başına sayılsaydı
        // kurbanın TC'sini bilen biri yanlış telefonlarla istek yağdırıp kurbanın OTP alma hakkını bitirebilirdi (hizmet engelleme).
        // Telefon başına ve IP başına sınırlar ayrıca durur (SMS bombalama / toplu deneme için).
        var windowStart = now - AuthPolicy.OtpHourlyWindow;
        var byPair = await db.OtpChallenges.AsNoTracking()
            .Where(c => c.NationalIdHash == nationalIdHash && c.PhoneHash == phoneHash && c.CreatedAtUtc >= windowStart)
            .Select(c => c.CreatedAtUtc).ToListAsync(cancellationToken);
        var byPhone = await db.OtpChallenges.AsNoTracking()
            .Where(c => c.PhoneHash == phoneHash && c.CreatedAtUtc >= windowStart)
            .Select(c => c.CreatedAtUtc).ToListAsync(cancellationToken);

        if (byPair.Count > 0)
        {
            var wait = byPair.Max() + AuthPolicy.OtpResendCooldown - now;
            if (wait > TimeSpan.Zero)
            {
                return AuthResult<bool>.Fail(AuthFailure.OtpCooldown, retryAfter: wait);
            }
        }

        foreach (var requests in new[] { byPair, byPhone })
        {
            if (requests.Count >= AuthPolicy.MaxOtpRequestsPerHour)
            {
                // En eski isteğin pencereden çıkacağı an.
                var wait = requests.Min() + AuthPolicy.OtpHourlyWindow - now;
                return AuthResult<bool>.Fail(AuthFailure.RateLimited, retryAfter: wait > TimeSpan.Zero ? wait : AuthPolicy.OtpResendCooldown);
            }
        }

        // --- Eşleşme: TC ile bulunur, telefon KARŞILAŞTIRILIR (telefon tanımlayıcı değil: ortak aile telefonu olabilir). ---
        var user = await db.Users.FirstOrDefaultAsync(u => u.NationalIdHash == nationalIdHash, cancellationToken);
        // Şifremi unuttum: Active hesap ve PIN'i kilitleme nedeniyle geçersiz kılınmış hesap (tek çıkış yolu bu akıştır).
        var statusMatches = command.Purpose == OtpPurpose.Activation
            ? user?.AccountStatus == AccountStatus.PendingActivation
            : user?.AccountStatus is AccountStatus.Active or AccountStatus.PasswordResetRequired;
        var matched = user is { IsActive: true } && statusMatches && user.PhoneNumber == phone;

        // Eşleşmeyen yolda da kod üretilip özetlenir ve satır yazılır: iki yolun işi ve süresi (SMS hariç) aynı kalsın.
        var challengeId = Guid.CreateVersion7();
        var code = OtpChallenge.GenerateCode();
        db.OtpChallenges.Add(new OtpChallenge
        {
            Id = challengeId,
            Purpose = command.Purpose,
            NationalIdHash = nationalIdHash,
            PhoneHash = phoneHash,
            UserId = matched ? user!.Id : null,
            CodeHash = OtpChallenge.HashCode(hasher, challengeId, code),
            CreatedAtUtc = now,
            ExpiresAtUtc = now + AuthPolicy.OtpLifetime,
        });
        await db.SaveChangesAsync(cancellationToken);

        if (matched)
        {
            try
            {
                await sms.SendAsync(phone, SmsTexts.OtpCode(code), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // SMS hatası istemciye YANSITILMAZ: yalnızca eşleşen hesaplarda hata dönmek hesabın varlığını ele verirdi.
                // Log'a yalnızca istisna yazılır (telefon/kod yok).
                logger.LogError(ex, "OTP SMS'i gönderilemedi.");
            }
        }

        return AuthResult<bool>.Ok(true);
    }
}
