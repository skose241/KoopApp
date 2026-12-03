using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

/// <summary>
/// Sunucu kuralı (belge, ilke 8): Admin rolüne mali izin eklenemez. Kural kodda tek yerdedir (AdminFinancialGuard); burada seed,
/// migration ve uygulama açılışı üzerinden sınanır.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class AccessInvariantTests(DatabaseFixture fixture) : UserManagementTestBase(fixture)
{
    [Fact]
    public async Task SeededDatabase_SatisfiesTheInvariant_AdminHoldsNoFinancialPermission_AndNewPermissionsAreOnTheRightRoles()
    {
        await WithDbAsync(async db =>
        {
            await RoleInvariantVerifier.VerifyAsync(db); // fırlatmamalı

            var claims = await (from r in db.Roles
                                join c in db.RoleClaims on r.Id equals c.RoleId
                                where c.ClaimType == PermissionClaimTypes.Permission && !r.Name!.StartsWith("TestRole-")
                                select new { r.Name, c.ClaimValue }).ToListAsync();
            var byRole = claims.GroupBy(c => c.Name!).ToDictionary(g => g.Key, g => g.Select(c => c.ClaimValue!).ToHashSet());

            Assert.DoesNotContain(byRole[Roles.Admin], PermissionCatalog.IsFinancial);
            Assert.DoesNotContain(Permissions.MembersPhoneChange, byRole[Roles.Admin]);
            Assert.Contains(Permissions.MembersPhoneChange, byRole[Roles.Employee]);
            Assert.Contains(Permissions.MembersPhoneChange, byRole[Roles.Accounting]);
            Assert.Contains(Permissions.UsersRolesApproveFinancial, byRole[Roles.Board]);
            Assert.Single(byRole, r => r.Value.Contains(Permissions.UsersRolesApproveFinancial));
            return 0;
        });
    }

    [Fact]
    public async Task Verifier_Throws_WhenAdminRoleHoldsAFinancialPermission_AndApplicationRefusesToStart()
    {
        var adminRoleId = await RoleIdAsync(Roles.Admin);
        var claim = new IdentityRoleClaim<Guid> { RoleId = adminRoleId, ClaimType = PermissionClaimTypes.Permission, ClaimValue = Permissions.MilkRecordsViewAll };
        await WithDbAsync(async db => { db.RoleClaims.Add(claim); await db.SaveChangesAsync(); return 0; });

        try
        {
            await WithDbAsync(async db =>
            {
                var ex = await Assert.ThrowsAsync<AdminFinancialPermissionException>(() => RoleInvariantVerifier.VerifyAsync(db));
                Assert.Contains(Permissions.MilkRecordsViewAll, ex.Message);
                return 0;
            });

            // Uygulama açılışı da durur (geliştirme/test ortamında bile bu hata yutulmaz).
            var startup = Record.Exception(() =>
            {
                using var client = Fixture.CreateClientWith(overrides: [new("Auth:PhoneChange:PasswordResetHoldHours", "72")]);
            });
            Assert.NotNull(startup);
            Assert.True(ContainsType<AdminFinancialPermissionException>(startup), startup.ToString());
        }
        finally
        {
            await WithDbAsync(async db =>
            {
                await db.RoleClaims.Where(c => c.RoleId == adminRoleId && c.ClaimValue == Permissions.MilkRecordsViewAll).ExecuteDeleteAsync();
                return 0;
            });
        }

        // Temizlendi: açılış yeniden çalışır.
        using var again = Fixture.CreateClientWith(overrides: [new("Auth:PhoneChange:PasswordResetHoldHours", "72")]);
    }

    [Fact]
    public async Task Verifier_Throws_ForAnyAdminCapableRole_NotOnlyTheOneNamedAdmin()
    {
        var role = new ApplicationRole($"TestRole-{Guid.NewGuid():N}", "Teknik");
        role.NormalizedName = role.Name!.ToUpperInvariant();
        await WithDbAsync(async db =>
        {
            db.Roles.Add(role);
            db.RoleClaims.Add(new IdentityRoleClaim<Guid> { RoleId = role.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = Permissions.UsersRolesManage });
            db.RoleClaims.Add(new IdentityRoleClaim<Guid> { RoleId = role.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = Permissions.ReportsExportsCreate });
            await db.SaveChangesAsync();
            return 0;
        });

        try
        {
            await WithDbAsync(async db =>
            {
                await Assert.ThrowsAsync<AdminFinancialPermissionException>(() => RoleInvariantVerifier.VerifyAsync(db));
                return 0;
            });
        }
        finally
        {
            await WithDbAsync(async db =>
            {
                await db.RoleClaims.Where(c => c.RoleId == role.Id).ExecuteDeleteAsync();
                await db.Roles.Where(r => r.Id == role.Id).ExecuteDeleteAsync();
                return 0;
            });
        }
    }

    [Fact]
    public async Task Seeder_RunsCleanlyWithTheCurrentCatalog_AndTheGuardItCallsRejectsAdminFinancial()
    {
        // Seed'in kullandığı katalog Admin'e mali izin vermiyorsa seed yazar; vermesi halinde AdminFinancialGuard seed'i durdurur.
        // (Seed kodu her rol için guard'ı çağırır; burada güncel katalogla çağrının sorunsuz geçtiği ve hata durumunda fırlatıldığı doğrulanır.)
        await using var scope = Fixture.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync();
        Assert.Throws<AdminFinancialPermissionException>(() =>
            AdminFinancialGuard.EnsureAllowed(Roles.Admin, [.. PermissionCatalog.DefaultRolePermissions[Roles.Admin], Permissions.ShopTransactionsViewAll]));
    }

    [Fact]
    public async Task Migration_GrantsNewPermissionsToExistingRoles_WithoutTouchingAdmin_AndIsIdempotent()
    {
        // Gerçek bir "yükseltme": bir önceki şemaya kadar migrate edilir, ESKİ izinlerle roller yazılır, sonra son migration uygulanır.
        var builder = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString) { Database = "koopapp_migration_test" };
        var options = new DbContextOptionsBuilder<KoopAppDbContext>().UseNpgsql(builder.ConnectionString).Options;

        await using var db = new KoopAppDbContext(options);
        await db.Database.EnsureDeletedAsync();
        try
        {
            var migrator = db.GetInfrastructure().GetRequiredService<IMigrator>();
            await migrator.MigrateAsync("20261203145507_LoginThrottlePerIp");

            var oldGrants = new Dictionary<string, string[]>
            {
                [Roles.Employee] = [Permissions.MilkRecordsCreate],
                [Roles.Accounting] = [Permissions.ContractsPricesManage],
                [Roles.Board] = [Permissions.SettlementsMonthsApprove],
                [Roles.Admin] = [Permissions.UsersRolesManage],
                [Roles.Farmer] = [Permissions.MembersRecordsViewOwn],
            };
            foreach (var (name, permissions) in oldGrants)
            {
                var role = new ApplicationRole(name, name) { NormalizedName = name.ToUpperInvariant() };
                db.Roles.Add(role);
                foreach (var permission in permissions)
                {
                    db.RoleClaims.Add(new IdentityRoleClaim<Guid> { RoleId = role.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = permission });
                }
            }

            await db.SaveChangesAsync();

            await db.Database.MigrateAsync(); // son migration (UserManagement)

            var after = (await (from r in db.Roles join c in db.RoleClaims on r.Id equals c.RoleId select new { r.Name, c.ClaimValue }).ToListAsync())
                .GroupBy(x => x.Name!).ToDictionary(g => g.Key, g => g.Select(x => x.ClaimValue!).Order().ToList());

            Assert.Equal(new[] { Permissions.MembersPhoneChange, Permissions.MilkRecordsCreate }.Order(), after[Roles.Employee]);
            Assert.Equal(new[] { Permissions.ContractsPricesManage, Permissions.MembersPhoneChange }.Order(), after[Roles.Accounting]);
            Assert.Equal(new[] { Permissions.SettlementsMonthsApprove, Permissions.UsersRolesApproveFinancial }.Order(), after[Roles.Board]);
            Assert.Equal([Permissions.UsersRolesManage], after[Roles.Admin]); // Admin'e dokunulmadı
            Assert.Equal([Permissions.MembersRecordsViewOwn], after[Roles.Farmer]);
            await RoleInvariantVerifier.VerifyAsync(db);

            // İdempotent: ikinci kez aynı SQL çalışsa izinler çoğalmaz (WHERE NOT EXISTS).
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "RoleClaims" ("RoleId", "ClaimType", "ClaimValue")
                SELECT r."Id", 'permission', g."Permission"
                FROM "Roles" r
                JOIN (VALUES ('Employee', 'Members.Phone.Change')) AS g("RoleName", "Permission") ON g."RoleName" = r."Name"
                WHERE NOT EXISTS (SELECT 1 FROM "RoleClaims" rc WHERE rc."RoleId" = r."Id" AND rc."ClaimType" = 'permission' AND rc."ClaimValue" = g."Permission")
                """);
            Assert.Equal(1, await db.RoleClaims.CountAsync(c => c.ClaimValue == Permissions.MembersPhoneChange && db.Roles.Any(r => r.Id == c.RoleId && r.Name == Roles.Employee)));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static bool ContainsType<T>(Exception? exception) where T : Exception
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is T)
            {
                return true;
            }

            if (e is AggregateException aggregate && aggregate.InnerExceptions.Any(ContainsType<T>))
            {
                return true;
            }
        }

        return false;
    }
}
