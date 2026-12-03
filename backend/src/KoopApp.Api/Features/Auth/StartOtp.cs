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
        // IP başına sınır ayrıca durur (rate limiter). Telefon başına saatlik sınır (SMS bombalama) YALNIZCA gerçekten SMS giden
        // (TC + telefon eşleşen, UserId dolu) istekleri sayar: eşleşmeyen istekler kota tüketirse, kurbanın telefonunu bilen biri
        // rastgele TC'lerle istek atıp o telefona OTP gitmesini engelleyebilirdi. Kota dolunca 429 DÖNÜLMEZ (429 eşleşmeyi sızdırır);
        // yanıt aynı 202 kalır ve SMS sessizce gönderilmez.
        var windowStart = now - AuthPolicy.OtpHourlyWindow;
        var byPair = await db.OtpChallenges.AsNoTracking()
            // Telefon değişikliği kodları (personelin başlattığı) kişinin kendi bekleme/saatlik sınırına SAYILMAZ: aksi halde değişiklikten
            // hemen sonra kişi kod isteyemez (429) ve bu yanıt (kayıtsız TC'de 202 olduğu için) hesabın varlığını ele verirdi.
            // Telefon başına SMS kotası (aşağıda) PhoneChange'i yine sayar: SMS bombalama koruması korunur.
            .Where(c => c.NationalIdHash == nationalIdHash && c.PhoneHash == phoneHash && c.CreatedAtUtc >= windowStart && c.Purpose != OtpPurpose.PhoneChange)
            .Select(c => c.CreatedAtUtc).ToListAsync(cancellationToken);
        var sentToPhone = await db.OtpChallenges.AsNoTracking()
            .CountAsync(c => c.PhoneHash == phoneHash && c.UserId != null && c.CreatedAtUtc >= windowStart, cancellationToken);
        var phoneQuotaFull = sentToPhone >= AuthPolicy.MaxOtpRequestsPerHour;

        if (byPair.Count > 0)
        {
            var wait = byPair.Max() + AuthPolicy.OtpResendCooldown - now;
            if (wait > TimeSpan.Zero)
            {
                return AuthResult<bool>.Fail(AuthFailure.OtpCooldown, retryAfter: wait);
            }
        }

        if (byPair.Count >= AuthPolicy.MaxOtpRequestsPerHour)
        {
            // En eski isteğin pencereden çıkacağı an.
            var wait = byPair.Min() + AuthPolicy.OtpHourlyWindow - now;
            return AuthResult<bool>.Fail(AuthFailure.RateLimited, retryAfter: wait > TimeSpan.Zero ? wait : AuthPolicy.OtpResendCooldown);
        }

        // --- Eşleşme: TC ile bulunur, telefon KARŞILAŞTIRILIR (telefon tanımlayıcı değil: ortak aile telefonu olabilir). ---
        var user = await db.Users.FirstOrDefaultAsync(u => u.NationalIdHash == nationalIdHash, cancellationToken);
        // Şifremi unuttum: Active hesap ve PIN'i kilitleme nedeniyle geçersiz kılınmış hesap (tek çıkış yolu bu akıştır).
        var statusMatches = command.Purpose == OtpPurpose.Activation
            ? user?.AccountStatus == AccountStatus.PendingActivation
            : user?.AccountStatus is AccountStatus.Active or AccountStatus.PasswordResetRequired;
        var matched = user is { IsActive: true } && statusMatches && user.PhoneNumber == phone;
        // Telefon değişikliği beklemesi (belge, ilke 10): aktif hesabın telefonu yeni değiştiyse, değişiklikten sonra ayarlanan süre
        // (varsayılan 72 saat) boyunca YENİ telefonla "PIN'imi unuttum" kodu gönderilmez; mevcut PIN çalışmaya devam eder.
        // Numaralandırma koruması: yanıt (202 + aynı metin) ve satır yazımı kota dolmuş yoldakiyle AYNIDIR; yalnızca SMS gitmez.
        var onHold = matched && command.Purpose == OtpPurpose.PasswordReset && user!.PasswordResetBlockedUntilUtc is { } holdUntil && now < holdUntil;
        // Telefon kotası dolmuşsa eşleşen istekte de yanıt aynıdır; yalnızca SMS gitmez ve satır "gönderilmiş" sayılmaz (UserId boş).
        var send = matched && !phoneQuotaFull && !onHold;

        // Eşleşmeyen yolda da kod üretilip özetlenir ve satır yazılır: iki yolun işi ve süresi (SMS hariç) aynı kalsın.
        var challengeId = Guid.CreateVersion7();
        var code = OtpChallenge.GenerateCode();
        db.OtpChallenges.Add(new OtpChallenge
        {
            Id = challengeId,
            Purpose = command.Purpose,
            NationalIdHash = nationalIdHash,
            PhoneHash = phoneHash,
            UserId = send ? user!.Id : null,
            CodeHash = OtpChallenge.HashCode(hasher, challengeId, code),
            CreatedAtUtc = now,
            ExpiresAtUtc = now + AuthPolicy.OtpLifetime,
        });
        await db.SaveChangesAsync(cancellationToken);

        if (onHold)
        {
            // Kişisel veri yok: yalnızca kullanıcı kimliği. Bilinçli bir gönderim engelidir, sessiz kayıp değil.
            logger.LogInformation("PIN sıfırlama kodu telefon değişikliği bekleme süresi nedeniyle gönderilmedi. UserId={UserId}", user!.Id);
        }

        if (send)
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
