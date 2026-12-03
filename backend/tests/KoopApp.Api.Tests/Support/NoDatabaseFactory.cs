using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace KoopApp.Api.TestSupport;

/// <summary>
/// Veritabanına hiç dokunmayan test sunucusu: açılış migration/seed'i kaldırılır.
/// Bu projedeki (birim) testler DB'siz çalışmalı; gerçek veritabanı testleri KoopApp.Api.IntegrationTests projesindedir.
/// </summary>
public class NoDatabaseFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var initializer = services.Single(d => d.ImplementationType == typeof(DatabaseInitializer));
            services.Remove(initializer);
        });
    }
}
