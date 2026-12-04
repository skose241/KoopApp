using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Infrastructure.Sms;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    // Tüm entegrasyon testleri tek veritabanını paylaşır; bu yüzden aynı koleksiyonda SIRAYLA çalışır.
    public const string Name = "Database";
}

/// <summary>
/// Gerçek PostgreSQL üzerinde (ayrı test veritabanı) çalışan test sunucusu.
/// Başlangıçta veritabanı SIFIRDAN kurulur: silinir, açılışta migration + seed ile yeniden oluşur.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    public const string EnvironmentVariable = "KOOPAPP_TEST_DB";

    public const string TestJwtKey = "yalnizca-test-icin-jwt-imza-anahtari-0123456789abcdef";

    public CapturingSmsSender Sms { get; } = new();

    public const string TestHashKey = "yalnizca-test-icin-hash-anahtari-0123456789abcdef";

    private WebApplicationFactory<Program>? _factory;
    private readonly List<WebApplicationFactory<Program>> _extraFactories = [];

    public string ConnectionString { get; private set; } = string.Empty;

    public IServiceProvider Services => _factory!.Services;

    public async Task InitializeAsync()
    {
        // Atlamak yerine BAŞARISIZ olur: sessizce atlanan entegrasyon testi, "her şey yeşil" yanılgısı yaratır.
        ConnectionString = Environment.GetEnvironmentVariable(EnvironmentVariable) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            throw new InvalidOperationException(
                $"{EnvironmentVariable} ortam değişkeni tanımlı değil. Entegrasyon testleri gerçek PostgreSQL ister. " +
                "Örnek: KOOPAPP_TEST_DB=\"Host=localhost;Port=5433;Database=koopapp_test;Username=koopapp;Password=koopapp_dev\" " +
                "(ayrıntı: backend/README.md).");
        }

        // Güvenlik: bu fixture veritabanını SİLER. Geliştirme veritabanını yanlışlıkla silmemek için ad '_test' ile bitmeli.
        var database = new NpgsqlConnectionStringBuilder(ConnectionString).Database ?? string.Empty;
        if (!database.EndsWith("_test", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{EnvironmentVariable} içindeki veritabanı adı '_test' ile bitmeli (bulunan: '{database}'); testler bu veritabanını siler.");
        }

        var options = new DbContextOptionsBuilder<KoopAppDbContext>().UseNpgsql(ConnectionString).Options;
        await using (var db = new KoopAppDbContext(options))
        {
            await db.Database.EnsureDeletedAsync();
        }

        // Sunucu ilk kez başlatılırken migration + seed çalışır (test ortamı "Testing": hata olursa gizlenmez, test patlar).
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            [
                new("ConnectionStrings:Default", ConnectionString),
                new("Database:MigrateOnStartup", "true"),
                // Test ortamı appsettings.Development.json'u yüklemez; TC hash anahtarı burada (yalnızca test) verilir.
                new("NationalId:HashKey", TestHashKey),
                new("Jwt:SigningKey", TestJwtKey),
                // Testler aynı (boş) IP'den gelir; IP sınırı ayrı bir testte düşük değerle sınanır.
                new("RateLimiting:Auth:PermitLimit", "100000"),
            ]));
            // Gerçek JWT şeması kullanılır; SMS göndericisi mesajları yakalar (yalnızca testte).
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<ISmsSender>(Sms);
                // Testler "farklı IP"yi X-Test-Client-Ip başlığıyla simüle eder (TestServer uzak adres vermez).
                services.AddSingleton<IClientIpResolver, HeaderClientIpResolver>();
            });
        });
        _ = _factory.Services; // sunucuyu şimdi başlat
    }

    public HttpClient CreateClient(Guid? userId = null)
    {
        return WithToken(_factory!.CreateClient(), userId);
    }

    /// <summary>Kullanıcı için GERÇEK bir JWT üretir (test başlığı/sahte şema yok).</summary>
    public HttpClient WithToken(HttpClient client, Guid? userId)
    {
        if (userId is { } id)
        {
            var (token, _) = _factory!.Services.GetRequiredService<IAccessTokenService>().Create(id);
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    /// <summary>
    /// Ayrı bir sunucu: sahte saat ve/veya yapılandırma ile. Zamanı ilerleten testler ortak sunucuyu bozmasın diye
    /// (zamana bağlı kurallar için gerçek bekleme yapılmaz).
    /// </summary>
    public HttpClient CreateClientWith(TimeProvider? time = null, IEnumerable<KeyValuePair<string, string?>>? overrides = null)
    {
        var factory = _factory!.WithWebHostBuilder(builder =>
        {
            if (overrides is not null)
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(overrides));
            }

            if (time is not null)
            {
                builder.ConfigureServices(services => services.AddSingleton(time));
            }
        });
        _extraFactories.Add(factory);
        return factory.CreateClient();
    }

    /// <summary>
    /// Aynı veritabanını kullanan, ancak yapılandırması değiştirilmiş ayrı bir sunucudan istemci üretir
    /// (ör. MemberImport:ValidateNationalIdChecksum=false).
    /// </summary>
    public HttpClient CreateClientWithConfiguration(IEnumerable<KeyValuePair<string, string?>> overrides, Guid? userId = null)
    {
        var factory = _factory!.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(overrides)));
        _extraFactories.Add(factory);
        return WithToken(factory.CreateClient(), userId);
    }

    /// <summary>Aynı veritabanını kullanan, servisleri değiştirilmiş ayrı bir sunucudan (ör. sahte hakediş kilidi) istemci üretir.</summary>
    public HttpClient CreateClientWithServices(Action<IServiceCollection> configure, Guid? userId = null)
    {
        var factory = _factory!.WithWebHostBuilder(builder => builder.ConfigureServices(configure));
        _extraFactories.Add(factory);
        return WithToken(factory.CreateClient(), userId);
    }

    /// <summary>Yeni bir kapsam (scope) açar: istek gibi, kendi DbContext + interceptor'larıyla.</summary>
    public AsyncServiceScope CreateScope() => _factory!.Services.CreateAsyncScope();

    /// <summary>
    /// Verilen izinlere sahip yeni bir kullanıcı oluşturur (kendine ait yeni bir rol aracılığıyla).
    /// Böylece testler ortak varsayılan rollere bağımlı olmaz ve birbirini etkilemez.
    /// </summary>
    public async Task<Guid> CreateUserWithPermissionsAsync(IEnumerable<string> permissions, bool isActive = true)
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();

        var role = new ApplicationRole($"TestRole-{Guid.NewGuid():N}", "Test rolü");
        role.NormalizedName = role.Name!.ToUpperInvariant();
        var user = new ApplicationUser
        {
            UserName = $"user-{Guid.NewGuid():N}",
            FullName = "Test Kullanıcı",
            IsActive = isActive,
        };
        user.NormalizedUserName = user.UserName.ToUpperInvariant();

        db.Roles.Add(role);
        db.Users.Add(user);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = role.Id });
        foreach (var permission in permissions)
        {
            db.RoleClaims.Add(new IdentityRoleClaim<Guid>
            {
                RoleId = role.Id,
                ClaimType = PermissionClaimTypes.Permission,
                ClaimValue = permission,
            });
        }

        await db.SaveChangesAsync();
        return user.Id;
    }

    public Task DisposeAsync()
    {
        foreach (var extra in _extraFactories)
        {
            extra.Dispose();
        }

        _factory?.Dispose();
        return Task.CompletedTask;
    }
}

/// <summary>Yalnızca test: istemci IP'sini X-Test-Client-Ip başlığından alır; yoksa tek (varsayılan) IP.</summary>
public sealed class HeaderClientIpResolver : IClientIpResolver
{
    public const string HeaderName = "X-Test-Client-Ip";

    public string Resolve(HttpContext context)
        => context.Request.Headers.TryGetValue(HeaderName, out var value) && value.Count > 0 ? value[0]! : "default-test-ip";
}
