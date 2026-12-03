using System.Security.Claims;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class AuditTests(DatabaseFixture fixture)
{
    private const string SecretHash = "super-gizli-parola-hash-degeri";
    private const string SecretStamp = "super-gizli-guvenlik-damgasi";

    private static ApplicationUser NewUser(string fullName) => new()
    {
        UserName = $"audit-{Guid.NewGuid():N}",
        FullName = fullName,
        PasswordHash = SecretHash,
        SecurityStamp = SecretStamp,
    };

    private static async Task<List<AuditLog>> LogsAsync(KoopAppDbContext db, string entityType, string entityId)
        => await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == entityType && a.EntityId == entityId)
            .OrderBy(a => a.OccurredAtUtc).ThenBy(a => a.Action)
            .ToListAsync();

    [Fact]
    public async Task Insert_WritesCreatedAudit_WithoutSensitiveFields()
    {
        var user = NewUser("Ayşe Yılmaz");
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();

        db.Users.Add(user);
        await db.SaveChangesAsync();

        var log = Assert.Single(await LogsAsync(db, nameof(ApplicationUser), user.Id.ToString()));
        Assert.Equal(AuditActions.Created, log.Action);
        Assert.Equal(AuditCategory.Technical, log.Category);
        Assert.Null(log.OldValues);
        Assert.Null(log.ActorUserId); // HTTP bağlamı yok -> sistem
        using var json = JsonDocument.Parse(log.NewValues!);
        // KVKK: kişisel alanın değeri değil işareti yazılır.
        Assert.Equal("<kişisel veri>", json.RootElement.GetProperty("FullName").GetString());
        Assert.DoesNotContain("Ayşe", log.NewValues);
        Assert.DoesNotContain(SecretHash, log.NewValues);
        Assert.DoesNotContain(SecretStamp, log.NewValues);
        Assert.False(json.RootElement.TryGetProperty("PasswordHash", out _));
        Assert.False(json.RootElement.TryGetProperty("SecurityStamp", out _));
    }

    [Fact]
    public async Task Update_WritesOldAndNewValues_OnlyForChangedFields()
    {
        var user = NewUser("Eski Ad");
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        db.Users.Add(user);
        await db.SaveChangesAsync();

        user.FullName = "Yeni Ad";
        await db.SaveChangesAsync();

        var logs = await LogsAsync(db, nameof(ApplicationUser), user.Id.ToString());
        var update = Assert.Single(logs, l => l.Action == AuditActions.Updated);
        using var oldJson = JsonDocument.Parse(update.OldValues!);
        using var newJson = JsonDocument.Parse(update.NewValues!);
        Assert.Equal("<değişti>", oldJson.RootElement.GetProperty("FullName").GetString());
        Assert.Equal("<değişti>", newJson.RootElement.GetProperty("FullName").GetString());
        Assert.DoesNotContain("Eski Ad", update.OldValues + update.NewValues);
        Assert.DoesNotContain("Yeni Ad", update.OldValues + update.NewValues);
        Assert.Single(oldJson.RootElement.EnumerateObject()); // yalnızca değişen alan
        Assert.Single(newJson.RootElement.EnumerateObject());
    }

    [Fact]
    public async Task Update_OfIgnoredFieldsOnly_WritesNoAudit_AndNeverLeaksThem()
    {
        var user = NewUser("Ad");
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        db.Users.Add(user);
        await db.SaveChangesAsync();

        user.PasswordHash = "baska-bir-hash-xyz";
        user.SecurityStamp = Guid.NewGuid().ToString();
        await db.SaveChangesAsync();

        var logs = await LogsAsync(db, nameof(ApplicationUser), user.Id.ToString());
        Assert.Single(logs); // yalnızca Created; hassas alan güncellemesi kayıt üretmedi
        Assert.DoesNotContain(logs, l => (l.OldValues ?? "").Contains(SecretHash) || (l.NewValues ?? "").Contains("baska-bir-hash-xyz"));
    }

    [Fact]
    public async Task ActorAndOnBehalfOf_AreRecorded()
    {
        var actorId = Guid.NewGuid();
        var farmerId = Guid.NewGuid();
        var user = NewUser("Çiftçi Adına Oluşturulan");

        await using var scope = fixture.CreateScope();
        // İsteği yapan kullanıcıyı simüle et (gerçekte kimlik doğrulama middleware'i bunu doldurur).
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actorId.ToString())], "Test")),
        };
        scope.ServiceProvider.GetRequiredService<IActingOnBehalfOf>().SetOnBehalfOf(farmerId);
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            db.Users.Add(user);
            await db.SaveChangesAsync();

            var log = Assert.Single(await LogsAsync(db, nameof(ApplicationUser), user.Id.ToString()));
            Assert.Equal(actorId, log.ActorUserId);
            Assert.Equal(farmerId, log.OnBehalfOfUserId);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    [Fact]
    public async Task RoleClaimAndUserRoleChanges_AreAudited_AsTechnical()
    {
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewAll]);

        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        var roleId = await db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).SingleAsync();

        var claimLog = Assert.Single(await LogsAsync(db, "RoleClaim", $"{roleId}/{PermissionClaimTypes.Permission}/{Permissions.MilkRecordsViewAll}"));
        Assert.Equal(AuditActions.Created, claimLog.Action);
        Assert.Equal(AuditCategory.Technical, claimLog.Category);

        var assignment = Assert.Single(await LogsAsync(db, "UserRole", $"{userId}/{roleId}"));
        Assert.Equal(AuditActions.Created, assignment.Action);

        // İzin kaldırma da kayda geçer.
        var claim = await db.RoleClaims.SingleAsync(c => c.RoleId == roleId);
        db.RoleClaims.Remove(claim);
        await db.SaveChangesAsync();

        var logs = await LogsAsync(db, "RoleClaim", $"{roleId}/{PermissionClaimTypes.Permission}/{Permissions.MilkRecordsViewAll}");
        Assert.Contains(logs, l => l.Action == AuditActions.Deleted && l.OldValues!.Contains(Permissions.MilkRecordsViewAll));
    }

    [Fact]
    public async Task AuditIgnoreAttribute_AndFinancialCategory_AreHonored()
    {
        // [AuditIgnore] ve Financial kategorisi için gerçek modelde henüz varlık yok; küçük bir deneme (probe) bağlamı kullanılır.
        var services = new ServiceCollection().AddSingleton<ICurrentUser, FakeCurrentUser>().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<ProbeContext>()
            .UseNpgsql(fixture.ConnectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(services))
            .Options;
        await using var db = new ProbeContext(options);
        await db.Database.ExecuteSqlRawAsync(
            """CREATE TABLE IF NOT EXISTS "Probes" ("Id" uuid PRIMARY KEY, "Name" text NOT NULL, "SecretNo" text NOT NULL, "Amount" numeric(18,2) NOT NULL)""");

        var probe = new Probe { Name = "Deneme", SecretNo = "12345678901", Amount = 10.5m };
        db.Probes.Add(probe);
        await db.SaveChangesAsync();

        var log = Assert.Single(await db.AuditLogs.Where(a => a.EntityType == nameof(Probe) && a.EntityId == probe.Id.ToString()).ToListAsync());
        Assert.Equal(AuditCategory.Financial, log.Category);
        Assert.Contains("Deneme", log.NewValues);
        Assert.DoesNotContain("12345678901", log.NewValues);
        Assert.DoesNotContain("SecretNo", log.NewValues);
    }

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public bool IsAuthenticated => false;
        public Guid? UserId => null;
        public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class Probe : IAuditable
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        [AuditIgnore] public string SecretNo { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public AuditCategory AuditCategory => AuditCategory.Financial;
    }

    private sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
    {
        public DbSet<Probe> Probes => Set<Probe>();
        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Probe>().ToTable("Probes");
            modelBuilder.ApplyConfiguration(new AuditLogConfiguration());
        }
    }
}
