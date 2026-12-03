using System.Reflection;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;

namespace KoopApp.Api.Features.System.GetSystemStatus;

// Dikey dilim (vertical slice): bir özelliğin sorgusu, yanıtı, handler'ı ve endpoint'i aynı klasörde durur.

public sealed record GetSystemStatusQuery;

public sealed record DatabaseStatus(bool Connected, string? Provider, string? Error);

public sealed record SystemStatusResponse(
    string ApiVersion,
    string Environment,
    DateTime ServerTimeUtc,
    DatabaseStatus Database);

public sealed class GetSystemStatusHandler(KoopAppDbContext db, IHostEnvironment environment, ILogger<GetSystemStatusHandler> logger)
    : IQueryHandler<GetSystemStatusQuery, SystemStatusResponse>
{
    public const string DatabaseUnreachableMessage = "Veritabanına bağlanılamadı.";

    public async Task<SystemStatusResponse> HandleAsync(GetSystemStatusQuery query, CancellationToken cancellationToken)
    {
        var provider = db.Database.ProviderName;
        DatabaseStatus database;

        try
        {
            // Bağlantıyı gerçekten dener. Veritabanı kapalıysa API çökmez; durum "connected=false" olarak bildirilir
            // (sağlık ekranının amacı da sorunu göstermektir).
            var connected = await db.Database.CanConnectAsync(cancellationToken);
            database = new DatabaseStatus(connected, provider, connected ? null : DatabaseUnreachableMessage);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // İstisna ayrıntısı (sunucu adı, kullanıcı vb. içerebilir) istemciye verilmez; yalnızca log'a yazılır.
            logger.LogWarning(ex, "Veritabanı bağlantı kontrolü başarısız oldu.");
            database = new DatabaseStatus(false, provider, DatabaseUnreachableMessage);
        }

        var version = typeof(GetSystemStatusHandler).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

        return new SystemStatusResponse(version, environment.EnvironmentName, DateTime.UtcNow, database);
    }
}
