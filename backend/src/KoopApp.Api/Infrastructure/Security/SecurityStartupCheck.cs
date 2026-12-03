using System.Reflection;
using KoopApp.Api.Features.Members.Import;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Infrastructure.Security;

/// <summary>
/// Güvenlik yapılandırması eksik/yanlışsa uygulamanın AÇILMASINI engeller (hızlı başarısız ol).
/// </summary>
// Neden açılışta: TC hash anahtarı sessizce boş kalırsa ilk içe aktarmada patlar ya da (daha kötüsü) zayıf anahtarla veri yazılır.
public sealed class SecurityStartupCheck(IServiceProvider services, IHostEnvironment environment) : IHostedService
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

        // Production'da TC kontrol hanesi doğrulaması KAPALI olamaz: bayrak yalnızca sahte TC'li örnek veri içindir.
        if (environment.IsProduction() && !services.GetRequiredService<IOptions<MemberImportOptions>>().Value.ValidateNationalIdChecksum)
        {
            throw new InvalidOperationException(
                "Production'da 'MemberImport:ValidateNationalIdChecksum' kapalı olamaz (yalnızca geliştirme içindir).");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
