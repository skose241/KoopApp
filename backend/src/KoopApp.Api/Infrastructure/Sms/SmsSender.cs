namespace KoopApp.Api.Infrastructure.Sms;

/// <summary>SMS gönderme soyutlaması. Gerçek sağlayıcı (Netgsm/İletiMerkezi) Faz 5'te yazılacak.</summary>
public interface ISmsSender
{
    /// <param name="phoneNumberE164">+905xxxxxxxxx</param>
    Task SendAsync(string phoneNumberE164, string message, CancellationToken cancellationToken);
}

/// <summary>
/// YALNIZCA geliştirme/test: mesajı (OTP dahil) konsola/loga yazar. Gerçek SMS gitmez.
/// Development ve Testing dışındaki ortamlarda KAYITLI DEĞİLDİR; başka bir sender kayıtlı değilse uygulama açılmaz (SecurityStartupCheck).
/// </summary>
// Bu, loga OTP yazılan TEK yerdir ve bilinçlidir: geliştiricinin kodu görmesinin yolu budur.
public sealed class DevelopmentConsoleSmsSender(ILogger<DevelopmentConsoleSmsSender> logger) : ISmsSender
{
    public Task SendAsync(string phoneNumberE164, string message, CancellationToken cancellationToken)
    {
        logger.LogWarning("[GELİŞTİRME SMS] {Phone}: {Message}", phoneNumberE164, message);
        return Task.CompletedTask;
    }
}

/// <summary>SMS metinleri (Türkçe, kısa).</summary>
public static class SmsTexts
{
    public static string OtpCode(string code) => $"KoopApp doğrulama kodunuz: {code}. 5 dakika geçerlidir. Kimseyle paylaşmayın.";
}
