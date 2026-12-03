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
