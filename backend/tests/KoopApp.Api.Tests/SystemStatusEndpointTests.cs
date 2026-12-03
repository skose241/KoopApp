using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

using KoopApp.Api.TestSupport;

namespace KoopApp.Api.Tests;

public class SystemStatusEndpointTests(NoDatabaseFactory factory)
    : IClassFixture<NoDatabaseFactory>
{
    [Fact]
    public async Task GetStatus_ReturnsOk_EvenWhenDatabaseIsUnreachable()
    {
        // Test gerçek veritabanına bağımlı olmasın diye kasıtlı olarak ulaşılamayan bir adres verilir.
        // Beklenen davranış: API 200 döner, database.connected=false olur.
        using var client = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            [
                new("ConnectionStrings:Default",
                    "Host=127.0.0.1;Port=1;Database=none;Username=x;Password=x;Timeout=1;Command Timeout=1"),
            ]))).CreateClient();

        var response = await client.GetAsync("/api/system/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.False(root.GetProperty("database").GetProperty("connected").GetBoolean());
        // İstisna ayrıntısı sızmamalı; sabit mesaj dönmeli.
        Assert.Equal("Veritabanına bağlanılamadı.", root.GetProperty("database").GetProperty("error").GetString());
        Assert.True(root.TryGetProperty("apiVersion", out _));
        Assert.True(root.TryGetProperty("serverTimeUtc", out _));
        Assert.False(string.IsNullOrEmpty(root.GetProperty("environment").GetString()));
    }
}
