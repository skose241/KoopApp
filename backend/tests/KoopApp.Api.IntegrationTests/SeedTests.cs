using System.Security.Claims;
using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class SeedTests(DatabaseFixture fixture)
{
    private static async Task<Dictionary<string, List<string>>> PermissionsByRoleAsync(KoopAppDbContext db)
    {
        var rows = await (
            from role in db.Roles
            join claim in db.RoleClaims on role.Id equals claim.RoleId
            where claim.ClaimType == PermissionClaimTypes.Permission && role.Name!.StartsWith("TestRole-") == false
            select new { role.Name, claim.ClaimValue }).ToListAsync();
        return rows.GroupBy(r => r.Name!).ToDictionary(g => g.Key, g => g.Select(r => r.ClaimValue!).Order().ToList());
    }

    [Fact]
    public async Task Seed_CreatesSixRoles_WithDisplayNamesAndDefaultPermissions()
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();

        var roles = await db.Roles.Where(r => !r.Name!.StartsWith("TestRole-")).ToListAsync();
        Assert.Equal(Roles.All.Select(r => r.Name).Order(), roles.Select(r => r.Name!).Order());
        Assert.All(roles, r => Assert.Equal(Roles.All.Single(d => d.Name == r.Name).DisplayName, r.DisplayName));

        var permissions = await PermissionsByRoleAsync(db);
        foreach (var (roleName, expected) in PermissionCatalog.DefaultRolePermissions)
        {
            Assert.Equal(expected.Order(), permissions[roleName]);
        }
    }

    [Fact]
    public async Task Seed_RunTwice_DoesNotDuplicate_AndDoesNotOverwriteChangedPermissions()
    {
        const string customPermission = "Custom.Added.ByAdmin";
        string removed;

        await using (var scope = fixture.CreateScope())
        {
            // Admin, Çiftçi rolünün izinlerini değiştirir: bir izni kaldırır, bir izin ekler.
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var farmer = await db.Roles.SingleAsync(r => r.Name == Roles.Farmer);
            var claim = await db.RoleClaims.FirstAsync(c => c.RoleId == farmer.Id && c.ClaimValue == Permissions.WarehouseStockView);
            removed = claim.ClaimValue!;
            db.RoleClaims.Remove(claim);
            db.RoleClaims.Add(new IdentityRoleClaim<Guid> { RoleId = farmer.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = customPermission });
            await db.SaveChangesAsync();
        }

        try
        {
            // Açılış tekrar çalışır (ikinci seed).
            await using (var scope = fixture.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync();
            }

            await using var verify = fixture.CreateScope();
            var db = verify.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var permissions = (await PermissionsByRoleAsync(db))[Roles.Farmer];

            Assert.DoesNotContain(removed, permissions); // kaldırılan izin geri gelmedi
            Assert.Contains(customPermission, permissions); // eklenen izin silinmedi
            Assert.Equal(Roles.All.Count, await db.Roles.CountAsync(r => !r.Name!.StartsWith("TestRole-"))); // çoğalmadı
        }
        finally
        {
            // Diğer testler varsayılan durumu beklediği için geri al.
            await using var scope = fixture.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var farmer = await db.Roles.SingleAsync(r => r.Name == Roles.Farmer);
            db.RoleClaims.RemoveRange(db.RoleClaims.Where(c => c.RoleId == farmer.Id && c.ClaimValue == customPermission));
            if (!await db.RoleClaims.AnyAsync(c => c.RoleId == farmer.Id && c.ClaimValue == removed))
            {
                db.RoleClaims.Add(new IdentityRoleClaim<Guid> { RoleId = farmer.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = removed });
            }

            await db.SaveChangesAsync();
        }
    }
}
