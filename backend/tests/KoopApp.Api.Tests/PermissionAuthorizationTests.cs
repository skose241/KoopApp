using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using KoopApp.Api.Authorization;
using KoopApp.Api.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Tests;

public class PermissionAuthorizationTests : IClassFixture<NoDatabaseFactory>
{
    private static readonly Guid AllowedUser = Guid.NewGuid();
    private static readonly Guid DeniedUser = Guid.NewGuid();

    private readonly NoDatabaseFactory _factory;

    public PermissionAuthorizationTests(NoDatabaseFactory factory) => _factory = factory;

    private sealed class FakePermissionService(Dictionary<Guid, HashSet<string>> permissions) : IPermissionService
    {
        public Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlySet<string>>(permissions.GetValueOrDefault(userId) ?? []);

        public async Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken)
            => (await GetPermissionsAsync(userId, cancellationToken)).Contains(permission);

        public void InvalidateAll() { }
    }

    private static AuthorizationHandlerContext ContextFor(ClaimsPrincipal user, string permission)
    {
        var requirement = new PermissionRequirement(permission);
        return new AuthorizationHandlerContext([requirement], user, null);
    }

    private static ClaimsPrincipal PrincipalOf(Guid userId)
        => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "Test"));

    private static FakePermissionService Fake() => new(new()
    {
        [AllowedUser] = [Permissions.UsersRolesManage],
        [DeniedUser] = [Permissions.MilkRecordsViewAll],
    });

    [Fact]
    public async Task Handler_Succeeds_WhenUserHasPermission()
    {
        var context = ContextFor(PrincipalOf(AllowedUser), Permissions.UsersRolesManage);

        await new PermissionAuthorizationHandler(Fake()).HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task Handler_DoesNotSucceed_WhenUserLacksPermission()
    {
        var context = ContextFor(PrincipalOf(DeniedUser), Permissions.UsersRolesManage);

        await new PermissionAuthorizationHandler(Fake()).HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task Handler_DoesNotSucceed_WhenNotAuthenticated()
    {
        var context = ContextFor(new ClaimsPrincipal(new ClaimsIdentity()), Permissions.UsersRolesManage);

        await new PermissionAuthorizationHandler(Fake()).HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task PolicyProvider_BuildsPermissionPolicy_AndDelegatesOthers()
    {
        var provider = new PermissionPolicyProvider(Options.Create(new AuthorizationOptions()));

        var policy = await provider.GetPolicyAsync(PermissionPolicyProvider.PolicyPrefix + Permissions.MilkRecordsCreate);

        Assert.NotNull(policy);
        Assert.Contains(policy.Requirements, r => r is PermissionRequirement { Permission: Permissions.MilkRecordsCreate });
        Assert.Null(await provider.GetPolicyAsync("baska-politika"));
    }

    [Fact]
    public void RequirePermission_Throws_ForUnknownPermission()
    {
        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();

        Assert.Throws<ArgumentException>(() => app.MapGet("/x", () => "x").RequirePermission("Yok.Boyle.Izin"));
    }

    private HttpClient CreateClient() => _factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
    {
        services.UseTestAuthentication();
        services.AddScoped<IPermissionService>(_ => Fake());
    })).CreateClient();

    [Fact]
    public async Task Endpoint_Returns401_WithoutAuthentication()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("/api/permissions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Endpoint_Returns403_WhenPermissionMissing()
    {
        using var client = CreateClient().AsUser(DeniedUser);

        var response = await client.GetAsync("/api/permissions");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Endpoint_Returns200_WhenPermissionPresent()
    {
        using var client = CreateClient().AsUser(AllowedUser);

        var response = await client.GetAsync("/api/permissions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<List<PermissionDto>>();
        Assert.Equal(PermissionCatalog.All.Count, body!.Count);
        Assert.All(body, p => Assert.False(string.IsNullOrEmpty(p.Description)));
    }

    [Fact]
    public async Task MyPermissions_Requires_OnlyAuthentication()
    {
        using var anonymous = CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/permissions")).StatusCode);

        using var client = CreateClient().AsUser(DeniedUser);
        var response = await client.GetAsync("/api/me/permissions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<MyPermissionsDto>();
        Assert.Equal(DeniedUser, body!.UserId);
        Assert.Equal([Permissions.MilkRecordsViewAll], body.Permissions);
    }

    private sealed record PermissionDto(string Name, string Description, string Group, bool IsFinancial);

    private sealed record MyPermissionsDto(Guid UserId, string[] Permissions);
}
