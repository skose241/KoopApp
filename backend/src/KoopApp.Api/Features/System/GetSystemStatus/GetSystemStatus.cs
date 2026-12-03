using System.Reflection;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Infrastructure.Persistence;

namespace KoopApp.Api.Features.System.GetSystemStatus;

// Dikey dilim (vertical slice): bir özelliğin sorgusu, yanıtı, handler'ı ve endpoint'i aynı klasörde durur.

public sealed record GetSystemStatusQuery;

public sealed record DatabaseStatus(
    bool Connected,
    [property: global::System.Text.Json.Serialization.JsonIgnore(Condition = global::System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Provider,
    string? Error);

/// <summary>
/// Development dışında yalnızca durum ve bağlantı bilgisi döner; ortam adı, sürüm, sağlayıcı gibi alanlar null kalır ve JSON'a yazılmaz
/// (anonim uçtan altyapı bilgisi sızdırmamak için).
/// </summary>
public sealed record SystemStatusResponse(
    string Status,
    DatabaseStatus Database,
    [property: global::System.Text.Json.Serialization.JsonIgnore(Condition = global::System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ApiVersion,
    [property: global::System.Text.Json.Serialization.JsonIgnore(Condition = global::System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Environment,
    [property: global::System.Text.Json.Serialization.JsonIgnore(Condition = global::System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTime? ServerTimeUtc);

public sealed class GetSystemStatusHandler(KoopAppDbContext db, IHostEnvironment environment, TimeProvider time, ILogger<GetSystemStatusHandler> logger)
    : IQueryHandler<GetSystemStatusQuery, SystemStatusResponse>
{
    public const string DatabaseUnreachableMessage = "Veritabanına bağlanılamadı.";

    public async Task<SystemStatusResponse> HandleAsync(GetSystemStatusQuery query, CancellationToken cancellationToken)
    {
        var detailed = environment.IsDevelopment();
        var provider = detailed ? db.Database.ProviderName : null;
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

        var status = database.Connected ? "ok" : "degraded";
        if (!detailed)
        {
            return new SystemStatusResponse(status, database, null, null, null);
        }

        var version = typeof(GetSystemStatusHandler).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        return new SystemStatusResponse(status, database, version, environment.EnvironmentName, time.GetUtcNow().UtcDateTime);
    }
}
