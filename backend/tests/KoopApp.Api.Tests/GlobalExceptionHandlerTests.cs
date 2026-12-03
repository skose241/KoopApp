using System.Net;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using KoopApp.Api.TestSupport;

namespace KoopApp.Api.Tests;

public class GlobalExceptionHandlerTests(NoDatabaseFactory factory)
    : IClassFixture<NoDatabaseFactory>
{
    private const string SecretMessage = "gizli-ic-ayrinti-parola=123";

    // Test uçları yalnızca bu test sınıfında, startup filter ile eklenir; üretim koduna girmez.
    // Filter, uygulamanın kendi middleware zincirinden SONRA çalışacak uçları ekler; bu yüzden
    // fırlatılan istisnalar gerçek UseExceptionHandler -> GlobalExceptionHandler yolundan geçer.
    private HttpClient CreateClient() => factory.WithWebHostBuilder(builder =>
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new TestEndpointsFilter()))).CreateClient();

    private sealed class TestEndpointsFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map("/test/validation", b => b.Run(_ => throw new ValidationException(
                [new ValidationFailure("Name", "Ad boş olamaz.")])));
            app.Map("/test/busy", b => b.Run(_ => throw new KoopApp.Api.Common.Errors.ImportBusyException()));
            app.Map("/test/conflict", b => b.Run(_ => throw new KoopApp.Api.Common.Errors.ImportConflictException()));
            app.Map("/test/boom", b => b.Run(_ => throw new InvalidOperationException(SecretMessage)));
        };
    }

    [Fact]
    public async Task ValidationException_Returns400ProblemJsonWithFieldErrors()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("/test/validation");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var messages = json.RootElement.GetProperty("errors").GetProperty("Name");
        Assert.Equal("Ad boş olamaz.", messages[0].GetString());
    }

    [Fact]
    public async Task ImportBusy_Returns429WithCodeAndRetryAfter_AndConflict_Returns409()
    {
        using var client = CreateClient();

        var busy = await client.GetAsync("/test/busy");
        Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
        Assert.True(busy.Headers.Contains("Retry-After"));
        using var busyJson = JsonDocument.Parse(await busy.Content.ReadAsStringAsync());
        Assert.Equal("import_busy", busyJson.RootElement.GetProperty("code").GetString());
        Assert.Contains("başka bir içe aktarma", busyJson.RootElement.GetProperty("detail").GetString());

        var conflict = await client.GetAsync("/test/conflict");
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var conflictJson = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync());
        Assert.Equal("import_conflict", conflictJson.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UnexpectedException_Returns500WithoutLeakingDetails()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("/test/boom");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(SecretMessage, body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain("   at ", body); // stack trace izi yok
    }
}
