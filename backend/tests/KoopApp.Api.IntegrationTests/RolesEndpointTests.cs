using System.Net;
using System.Net.Http.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class RolesEndpointTests(DatabaseFixture fixture)
{
    private sealed record RoleDto(Guid Id, string Name, string DisplayName, string[] Permissions);

    private sealed record MyPermissionsDto(Guid UserId, string[] Permissions);

    [Fact]
    public async Task GetRoles_Returns401_WithoutAuthentication()
    {
        using var client = fixture.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/roles")).StatusCode);
    }

    [Fact]
    public async Task GetRoles_Returns403_WithoutPermission()
    {
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewAll]);
        using var client = fixture.CreateClient(userId);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/roles")).StatusCode);
    }

    [Fact]
    public async Task GetRoles_Returns403_ForInactiveUser_EvenWithPermission()
    {
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.UsersRolesManage], isActive: false);
        using var client = fixture.CreateClient(userId);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/roles")).StatusCode);
    }

    [Fact]
    public async Task GetRoles_Returns200_WithSeededRolesAndPermissions()
    {
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.UsersRolesManage]);
        using var client = fixture.CreateClient(userId);

        var response = await client.GetAsync("/api/roles");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var roles = (await response.Content.ReadFromJsonAsync<List<RoleDto>>())!;
        var admin = roles.Single(r => r.Name == Roles.Admin);
        Assert.Equal("Admin", admin.DisplayName);
        Assert.Contains(Permissions.UsersRolesManage, admin.Permissions);
        var board = roles.Single(r => r.Name == Roles.Board);
        Assert.Equal("Yönetim Kurulu", board.DisplayName);
        Assert.Equal(PermissionCatalog.DefaultRolePermissions[Roles.Board].Order(), board.Permissions.Order());
    }

    [Fact]
    public async Task MyPermissions_ReturnsUnionOfRoles_FromDatabase()
    {
        // İki ayrı rolden gelen izinlerin birleşimi (bir kişi birden fazla role sahip olabilir).
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewAll]);
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var second = new Api.Identity.ApplicationRole($"TestRole-{Guid.NewGuid():N}", "İkinci");
            second.NormalizedName = second.Name!.ToUpperInvariant();
            db.Roles.Add(second);
            db.UserRoles.Add(new() { UserId = userId, RoleId = second.Id });
            db.RoleClaims.Add(new() { RoleId = second.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = Permissions.WarehouseStockView });
            db.RoleClaims.Add(new() { RoleId = second.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = Permissions.MilkRecordsViewAll });
            await db.SaveChangesAsync();
        }

        using var client = fixture.CreateClient(userId);
        var response = await client.GetAsync("/api/me/permissions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<MyPermissionsDto>())!;
        Assert.Equal(userId, body.UserId);
        Assert.Equal([Permissions.MilkRecordsViewAll, Permissions.WarehouseStockView], body.Permissions);
    }

    [Fact]
    public async Task PermissionChange_TakesEffectImmediately_DespiteCache()
    {
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.UsersRolesManage]);
        using var client = fixture.CreateClient(userId);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/roles")).StatusCode); // önbelleğe girdi

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var roleId = await db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).SingleAsync();
            db.RoleClaims.RemoveRange(await db.RoleClaims.Where(c => c.RoleId == roleId).ToListAsync());
            await db.SaveChangesAsync(); // interceptor önbelleği temizler
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/roles")).StatusCode);
    }
}
