using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Infrastructure.Persistence;

/// <summary>
/// Uygulama başlarken (istek kabul etmeden önce) isteğe bağlı migration uygular, ardından rol/izin seed'ini çalıştırır.
/// </summary>
// Neden IHostedService: işin istek kabulünden ÖNCE bitmesi garanti olsun (web sunucusu hosted service'lerden sonra başlar).
public sealed class DatabaseInitializer(
    IServiceProvider services, IConfiguration configuration, IHostEnvironment environment, ILogger<DatabaseInitializer> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Derleme sırasında OpenAPI belgesi üretilirken uygulama (GetDocument.Insider altında) ayağa kaldırılır;
        // bu durumda veritabanına dokunulmaz: derleme DB gerektirmemeli (CI'da yok, geliştiricide kapalı olabilir).
        if (Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider")
        {
            return;
        }

        // KARAR: Migration açılışta yalnızca yapılandırma açıksa uygulanır (appsettings.Development.json'da açık, varsayılan KAPALI).
        // Neden production'da kapalı: şemayı yanlışlıkla/yarış halinde (birden fazla kopya) değiştirmek veri kaybettirebilir;
        // production'da migration bilinçli, yedek alındıktan sonra elle uygulanır (bkz. backend/README.md).
        var migrate = configuration.GetValue<bool>("Database:MigrateOnStartup");

        try
        {
            await using var scope = services.CreateAsyncScope();

            if (migrate)
            {
                await scope.ServiceProvider.GetRequiredService<KoopAppDbContext>().Database.MigrateAsync(cancellationToken);
            }

            await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(cancellationToken);
            await scope.ServiceProvider.GetRequiredService<BootstrapAdminSeeder>().SeedAsync(cancellationToken);
            await scope.ServiceProvider.GetRequiredService<BootstrapBoardSeeder>().SeedAsync(cancellationToken);
            await scope.ServiceProvider.GetRequiredService<Demo.DemoDataSeeder>().SeedAsync(cancellationToken); // yalnızca DemoData:Enabled iken

            // Değişmez denetimi: Admin rolü mali izin taşıyamaz (belge, ilke 8). İhlalde uygulama açılmaz (geliştirmede de).
            await RoleInvariantVerifier.VerifyAsync(scope.ServiceProvider.GetRequiredService<KoopAppDbContext>(), cancellationToken);
        }
        catch (Exception ex) when (environment.IsDevelopment() && ex is not (OperationCanceledException or Authorization.AdminFinancialPermissionException or StartupConfigurationException))
        {
            // Geliştirmede veritabanı kapalıysa API yine de açılır; durum ekranı (/api/system/status) sorunu zaten gösterir.
            // Production'da hata fırlatılır: veritabanı hazır değilse uygulamanın çalışıyormuş gibi davranması daha kötüdür.
            logger.LogError(ex, "Veritabanı hazırlanamadı (migration/seed atlandı).");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
