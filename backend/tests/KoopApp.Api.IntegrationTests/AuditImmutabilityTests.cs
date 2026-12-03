using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class AuditImmutabilityTests(DatabaseFixture fixture)
{
    // 23001 = restrict_violation: migration'daki tetikleyicinin fırlattığı hata kodu.
    private const string RestrictViolation = "23001";

    private async Task<(KoopAppDbContext Db, AsyncServiceScope Scope, Guid Id)> InsertRowAsync()
    {
        var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        var log = new AuditLog
        {
            OccurredAtUtc = DateTime.UtcNow,
            Action = "Probe",
            EntityType = "ImmutabilityProbe",
            EntityId = Guid.NewGuid().ToString(),
            Category = AuditCategory.Technical,
        };
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();
        return (db, scope, log.Id);
    }

    [Fact]
    public async Task Update_IsRejectedByDatabaseTrigger()
    {
        var (db, scope, id) = await InsertRowAsync();
        await using var _ = scope;

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "AuditLogs" SET "Action" = 'Hacked' WHERE "Id" = {id}"""));

        Assert.Equal(RestrictViolation, ex.SqlState);
    }

    [Fact]
    public async Task Delete_IsRejectedByDatabaseTrigger()
    {
        var (db, scope, id) = await InsertRowAsync();
        await using var _ = scope;

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "AuditLogs" WHERE "Id" = {id}"""));

        Assert.Equal(RestrictViolation, ex.SqlState);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Id == id)); // kayıt yerinde duruyor
    }

    [Fact]
    public async Task Truncate_IsRejectedByDatabaseTrigger()
    {
        var (db, scope, _) = await InsertRowAsync();
        await using var _s = scope;

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("""TRUNCATE TABLE "AuditLogs" """));

        Assert.Equal(RestrictViolation, ex.SqlState);
    }

    [Fact]
    public async Task EntityFramework_ModifyAndRemove_AreAlsoRejected()
    {
        // EF üzerinden de (yanlışlıkla) yazılsa veritabanı reddeder.
        var (db, scope, id) = await InsertRowAsync();
        await using var _ = scope;

        await Assert.ThrowsAsync<PostgresException>(() => db.AuditLogs.Where(a => a.Id == id).ExecuteDeleteAsync());

        var tracked = await db.AuditLogs.SingleAsync(a => a.Id == id);
        db.AuditLogs.Remove(tracked);
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(RestrictViolation, ((PostgresException)ex.InnerException!).SqlState);
    }
}
