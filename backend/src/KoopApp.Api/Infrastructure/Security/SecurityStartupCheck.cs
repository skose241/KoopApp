using System.Reflection;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Persistence.Demo;
using KoopApp.Api.Infrastructure.Sms;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Infrastructure.Security;

/// <summary>
/// Güvenlik yapılandırması eksik/yanlışsa uygulamanın AÇILMASINI engeller (hızlı başarısız ol).
/// </summary>
// Neden açılışta: TC hash anahtarı sessizce boş kalırsa ilk içe aktarmada patlar ya da (daha kötüsü) zayıf anahtarla veri yazılır.
public sealed class SecurityStartupCheck(IServiceProvider services, IHostEnvironment environment, IConfiguration configuration) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Derleme sırasında OpenAPI üretilirken uygulama ayağa kaldırılır; o sırada gizli anahtar beklenmez.
        if (Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider")
        {
            return Task.CompletedTask;
        }

        // Anahtar eksik/kısaysa constructor fırlatır.
        _ = services.GetRequiredService<INationalIdProtector>();

        // JWT imza anahtarı: boş/kısaysa açılış durur (Development'ta appsettings.Development.json'daki geliştirme değeri vardır).
        var jwt = services.GetRequiredService<IOptions<JwtOptions>>().Value;
        if (string.IsNullOrWhiteSpace(jwt.SigningKey) || jwt.SigningKey.Length < JwtOptions.MinimumSigningKeyLength)
        {
            throw new InvalidOperationException(
                $"'{JwtOptions.SectionName}:SigningKey' tanımlı değil ya da {JwtOptions.MinimumSigningKeyLength} karakterden kısa. " +
                "Production'da ortam değişkeniyle verin (Jwt__SigningKey). Değişirse tüm access token'lar geçersiz olur.");
        }

        // Demo verisi yalnızca geliştirme içindir (uydurma kimlikli hesaplar yaratır): Production'da açık olamaz.
        if (environment.IsProduction() && services.GetRequiredService<IOptions<DemoDataOptions>>().Value.Enabled)
        {
            throw new InvalidOperationException(
                "Production'da 'DemoData:Enabled' açık olamaz (demo verisi yalnızca geliştirme içindir).");
        }

        // Data Protection anahtarları şifresiz kalamaz (Development/Testing hariç): veritabanı sızarsa şifreli TC'ler de çözülür.
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
        {
            var certificate = new DataProtectionCertificateOptions();
            configuration.GetSection(DataProtectionCertificateOptions.SectionName).Bind(certificate);
            if (!certificate.IsConfigured || !File.Exists(certificate.CertificatePath))
            {
                throw new InvalidOperationException(
                    "Data Protection anahtar şifrelemesi yapılandırılmamış: 'DataProtection:CertificatePath' (var olan bir .pfx dosyası) ve " +
                    "ortam değişkeniyle 'DataProtection__CertificatePassword' verilmeli. Anahtarlar veritabanında şifresiz bırakılamaz.");
            }
        }

        // SMS sender: OTP gönderilemeyen bir sistem kimsenin giremediği sistemdir. Gerçek sağlayıcı Faz 5'te; o zamana dek
        // yalnızca Development/Testing'de konsol göndericisi kayıtlıdır.
        if (services.GetService<ISmsSender>() is null)
        {
            throw new InvalidOperationException(
                "Kayıtlı bir ISmsSender yok. Geliştirme dışı ortamlarda gerçek SMS sağlayıcısı (Faz 5) kaydedilmeden uygulama açılmaz.");
        }

        // Production'da TC kontrol hanesi doğrulaması KAPALI olamaz: bayrak yalnızca sahte TC'li örnek veri içindir.
        if (environment.IsProduction() && !services.GetRequiredService<IOptions<MemberImportOptions>>().Value.ValidateNationalIdChecksum)
        {
            throw new InvalidOperationException(
                "Production'da 'MemberImport:ValidateNationalIdChecksum' kapalı olamaz (yalnızca geliştirme içindir).");
        }

        // Kurul ile Admin aynı TC/telefonu paylaşamaz (veritabanından bağımsız yapılandırma denetimi; hata mesajı değer içermez).
        BootstrapBoardSeeder.ValidateConfiguration(
            services.GetRequiredService<IOptions<BootstrapBoardOptions>>().Value,
            services.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
