using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Persistence.Demo;
using KoopApp.Api.Infrastructure.Sms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

/// <summary>
/// Kurul bootstrap'i ve demo verisi: her test KENDİ geçici veritabanında, tam açılış (hosted service) akışıyla sınanır.
/// Neden ayrı veritabanı: ortak test veritabanında "aktif Kurul üyesi yok" durumu kurulamaz ve demo verisi (yüzlerce süt kaydı)
/// diğer testlerin toplamlarını bozardı.
/// </summary>
public sealed class SeedConfigurationTests : IAsyncLifetime
{
    private const string BoardTc = "10000001136";
    private const string BoardPhone = "05550000002";
    private const string AdminTc = "10000000078";
    private const string AdminPhone = "05550000001";

    private readonly string _baseConnection = Environment.GetEnvironmentVariable(DatabaseFixture.EnvironmentVariable)
        ?? throw new InvalidOperationException($"{DatabaseFixture.EnvironmentVariable} tanımlı değil.");
    private readonly string _database = $"koopapp_seed_{Guid.NewGuid():N}"[..28] + "_test";
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    private string Connection => new NpgsqlConnectionStringBuilder(_baseConnection) { Database = _database }.ConnectionString;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var f in _factories)
        {
            f.Dispose();
        }

        NpgsqlConnection.ClearAllPools();
        var options = new DbContextOptionsBuilder<KoopAppDbContext>().UseNpgsql(Connection).Options;
        await using var db = new KoopAppDbContext(options);
        await db.Database.EnsureDeletedAsync();
    }

    private WebApplicationFactory<Program> Start(params (string Key, string? Value)[] config)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
            [
                new("ConnectionStrings:Default", Connection),
                new("Database:MigrateOnStartup", "true"),
                new("NationalId:HashKey", DatabaseFixture.TestHashKey),
                new("Jwt:SigningKey", DatabaseFixture.TestJwtKey),
                .. config.Select(x => new KeyValuePair<string, string?>(x.Key, x.Value)),
            ]));
            builder.ConfigureServices(s => s.AddSingleton<ISmsSender>(new CapturingSmsSender()));
        });
        _factories.Add(factory);
        _ = factory.Services; // açılış akışını (migration + seed) şimdi çalıştır
        return factory;
    }

    private static (string, string?)[] BoardConfig(string tc = BoardTc, string phone = BoardPhone)
        =>
        [
            ("Bootstrap:Admin:NationalId", AdminTc), ("Bootstrap:Admin:PhoneNumber", AdminPhone), ("Bootstrap:Admin:FullName", "Test Admin"),
            ("Bootstrap:Board:NationalId", tc), ("Bootstrap:Board:PhoneNumber", phone), ("Bootstrap:Board:FullName", "Test Kurul"),
        ];

    private static async Task<T> WithDb<T>(WebApplicationFactory<Program> f, Func<KoopAppDbContext, Task<T>> action)
    {
        await using var scope = f.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<KoopAppDbContext>());
    }

    private static Task<List<string>> RoleNamesOfAsync(KoopAppDbContext db, string userName)
        => (from u in db.Users
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            where u.UserName == userName
            select r.Name!).ToListAsync();

    [Fact]
    public async Task Board_IsCreated_WithoutProposal_PendingActivation_AndAudited_ThenSkippedOnRestart()
    {
        var factory = Start(BoardConfig());
        await AssertBoardOnceAsync(factory);

        // İkinci açılış (Kurul üyesi artık var): hiçbir şey eklenmez.
        var second = Start(BoardConfig());
        await AssertBoardOnceAsync(second);
    }

    private static async Task AssertBoardOnceAsync(WebApplicationFactory<Program> factory)
    {
        await WithDb(factory, async db =>
        {
            var board = await db.Users.AsNoTracking().SingleAsync(u => u.UserName == BootstrapBoardSeeder.BoardUserName);
            Assert.Equal(AccountStatus.PendingActivation, board.AccountStatus);
            Assert.Null(board.PasswordHash);
            Assert.True(board.IsActive);
            Assert.Equal([Roles.Board], await RoleNamesOfAsync(db, board.UserName!));
            Assert.Equal(0, await db.RoleAssignmentProposals.CountAsync()); // öneri/onay akışı yok

            var audit = await db.AuditLogs.AsNoTracking().Where(a => a.Action == AuditActions.RoleAssignedByBootstrap).ToListAsync();
            var entry = Assert.Single(audit);
            Assert.Equal(board.Id.ToString(), entry.EntityId);
            Assert.Contains("Kurulum yapılandırmasıyla atandı", entry.NewValues);
            Assert.DoesNotContain(BoardTc, entry.NewValues + entry.OldValues);
            Assert.DoesNotContain(BoardTc, string.Concat(await db.AuditLogs.Select(a => a.NewValues).ToListAsync()));

            var boardRoleHolders = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where r.Name == Roles.Board select ur.UserId).CountAsync();
            Assert.Equal(1, boardRoleHolders);
            return 0;
        });
    }

    [Fact]
    public async Task Board_IsSkipped_WhenAnActiveBoardMemberAlreadyExists()
    {
        var first = Start(BoardConfig());
        _ = first;

        // Başka kişi yapılandırılsa da (zaten aktif Kurul üyesi var) ikinci Kurul üyesi açılmaz.
        var other = Start(BoardConfig(tc: "10000002294", phone: "05550000003"));
        await WithDb(other, async db =>
        {
            Assert.Equal(1, await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where r.Name == Roles.Board select ur.UserId).CountAsync());
            return 0;
        });
    }

    [Fact]
    public async Task Board_PassiveBoardAccount_IsNotTakenOverNorDuplicated()
    {
        var first = Start(BoardConfig());
        await WithDb(first, async db =>
        {
            await db.Users.Where(u => u.UserName == BootstrapBoardSeeder.BoardUserName).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));
            return 0;
        });

        // Pasif Kurul üyesi "aktif üye yok" demektir ama aynı TC/kullanıcı adı zaten var: otomatik devralınmaz, yenisi de açılmaz.
        var again = Start(BoardConfig());
        await WithDb(again, async db =>
        {
            Assert.Equal(1, await db.Users.CountAsync(u => u.UserName == BootstrapBoardSeeder.BoardUserName));
            return 0;
        });
    }

    [Fact]
    public void Board_SameAsAdminInConfiguration_StopsStartup()
    {
        var ex = Assert.ThrowsAny<Exception>(() => Start(BoardConfig(tc: AdminTc)));
        Assert.Contains("Bootstrap:Board", Flatten(ex));
        Assert.DoesNotContain(AdminTc, Flatten(ex));
    }

    [Fact]
    public void Board_SamePhoneAsAdmin_StopsStartup()
    {
        var ex = Assert.ThrowsAny<Exception>(() => Start(BoardConfig(phone: AdminPhone)));
        Assert.Contains("Bootstrap:Board", Flatten(ex));
    }

    [Fact]
    public void Board_MatchingAnExistingAdminAccountInDatabase_StopsStartup()
    {
        // Admin veritabanında var (önceki açılışta oluştu); bu kez Admin yapılandırması yok, ama Kurul aynı TC'yi istiyor.
        _ = Start(("Bootstrap:Admin:NationalId", AdminTc), ("Bootstrap:Admin:PhoneNumber", AdminPhone), ("Bootstrap:Admin:FullName", "Test Admin"));
        var ex = Assert.ThrowsAny<Exception>(() => Start(("Bootstrap:Board:NationalId", AdminTc), ("Bootstrap:Board:PhoneNumber", "05550000002"), ("Bootstrap:Board:FullName", "Test Kurul")));
        Assert.Contains("Admin", Flatten(ex));
    }

    [Fact]
    public async Task EmptyBoardConfiguration_CreatesNothing()
    {
        var factory = Start();
        await WithDb(factory, async db =>
        {
            Assert.False(await db.Users.AnyAsync(u => u.UserName == BootstrapBoardSeeder.BoardUserName));
            Assert.Equal(0, await db.Members.CountAsync());
            return 0;
        });
    }

    [Fact]
    public async Task DemoData_IsLoaded_Once_AndNotRepeatedOnRestart()
    {
        var factory = Start(BoardConfig().Append(("DemoData:Enabled", "true")).ToArray());
        var snapshot = await SnapshotAsync(factory);

        var today = KoopApp.Domain.Milk.TurkeyTime.Today(TimeProvider.System);
        await WithDb(factory, async db =>
        {
            Assert.Equal(5, snapshot.Members);
            Assert.Equal(DemoDataPlan.MilkEntries(today).Count, snapshot.MilkRecords);
            Assert.Equal(0, await db.MilkRecords.CountAsync(r => r.Date >= today)); // bugün için kayıt yok

            // Roller doğrudan atanmış; hesaplar aktivasyon bekliyor, PIN yok.
            Assert.Equal([Roles.Accounting], await RoleNamesOfAsync(db, "demo-muhasebe"));
            Assert.Equal([Roles.Employee], await RoleNamesOfAsync(db, "demo-calisan"));
            Assert.Equal([Roles.Cashier], await RoleNamesOfAsync(db, "demo-kasiyer"));
            Assert.Equal([Roles.Farmer], await RoleNamesOfAsync(db, "DEMO-003"));
            var demoUsers = await db.Users.Where(u => u.UserName!.StartsWith("demo-") || u.UserName.StartsWith("DEMO-")).ToListAsync();
            Assert.Equal(8, demoUsers.Count);
            Assert.All(demoUsers, u =>
            {
                Assert.Equal(AccountStatus.PendingActivation, u.AccountStatus);
                Assert.Null(u.PasswordHash);
            });
            Assert.Equal(0, await db.RoleAssignmentProposals.CountAsync());
            Assert.Equal(2, await db.Products.CountAsync(p => p.Category == KoopApp.Api.Features.Pricing.ProductCategory.Feed));
            Assert.Equal(1, await db.Products.CountAsync(p => p.Category == KoopApp.Api.Features.Pricing.ProductCategory.Milk)); // süt tek ürün kaldı
            Assert.True(await db.Prices.AnyAsync(p => p.CancelledAtUtc != null));
            return 0;
        });

        var second = Start(BoardConfig().Append(("DemoData:Enabled", "true")).ToArray());
        Assert.Equal(snapshot, await SnapshotAsync(second));
    }

    [Fact]
    public async Task DemoData_Disabled_ByDefault_AddsNothing()
    {
        var factory = Start(BoardConfig());
        var snapshot = await SnapshotAsync(factory);
        Assert.Equal(0, snapshot.Members);
        Assert.Equal(0, snapshot.MilkRecords);
    }

    [Fact]
    public async Task DemoData_DoesNotTouchExistingData_AndSkipsOnIdentityConflict()
    {
        // Demo kimliklerinden biri (telefon) başka bir hesapta: hiçbir demo verisi yazılmaz.
        var factory = Start(BoardConfig());
        await WithDb(factory, async db =>
        {
            db.Users.Add(new ApplicationUser { UserName = "baska", NormalizedUserName = "BASKA", FullName = "Baska", PhoneNumber = "+905550000006" });
            await db.SaveChangesAsync();
            return 0;
        });

        var again = Start(BoardConfig().Append(("DemoData:Enabled", "true")).ToArray());
        var snapshot = await SnapshotAsync(again);
        Assert.Equal(0, snapshot.Members);
        Assert.Equal(0, snapshot.MilkRecords);
        await WithDb(again, async db =>
        {
            Assert.True(await db.Users.AnyAsync(u => u.UserName == "baska"));
            return 0;
        });
    }

    private static Task<Snapshot> SnapshotAsync(WebApplicationFactory<Program> f) => WithDb(f, async db => new Snapshot(
        await db.Users.CountAsync(), await db.Members.CountAsync(), await db.MilkRecords.CountAsync(), await db.Prices.CountAsync(),
        await db.Products.CountAsync(), await db.Suppliers.CountAsync(), await db.UserRoles.CountAsync()));

    private sealed record Snapshot(int Users, int Members, int MilkRecords, int Prices, int Products, int Suppliers, int UserRoles);

    private static string Flatten(Exception ex)
    {
        var text = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException!)
        {
            text.Add(e.Message);
        }

        return string.Join(" | ", text);
    }
}
