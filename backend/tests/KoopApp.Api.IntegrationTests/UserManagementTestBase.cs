using System.Net.Http.Json;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Api.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Kullanıcı yönetimi entegrasyon testlerinin ortak yardımcıları (gerçek PostgreSQL, gerçek JWT).</summary>
public abstract class UserManagementTestBase(DatabaseFixture fixture)
{
    protected const string Pin = "739518";

    protected static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    protected DatabaseFixture Fixture { get; } = fixture;

    /// <summary>Test kişisi. TC ve telefon SAHTE ama biçimce geçerli.</summary>
    protected sealed record Person(Guid UserId, string NationalId, string PhoneLocal, string PhoneE164);

    protected sealed record ProblemBody(int Status, string? Title, string? Detail, string? Code);

    protected sealed record LoginSession(string AccessToken, string RefreshToken);

    /// <summary>
    /// Doğrudan veritabanına gerçek rollerle (rol adıyla; yalnızca TEST kurulumu için) kişi yazar. Aktive edilmiş kişinin PIN'i <see cref="Pin"/>'dir.
    /// </summary>
    protected async Task<Person> CreatePersonAsync(string[] roleNames, bool activated = true, bool isActive = true, bool member = false)
    {
        var nationalId = FakeNationalId.Create();
        var local = FakeNationalId.CreatePhone();
        var e164 = "+90" + local[1..];

        await using var scope = Fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<INationalIdProtector>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<ApplicationUser>>();

        var user = new ApplicationUser
        {
            FullName = $"Test Kişi {Guid.NewGuid():N}"[..24],
            PhoneNumber = e164,
            NationalIdEncrypted = protector.Encrypt(nationalId),
            NationalIdHash = protector.ComputeLookupHash(nationalId),
            IsActive = isActive,
            AccountStatus = activated ? AccountStatus.Active : AccountStatus.PendingActivation,
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };
        user.UserName = "t-" + user.Id.ToString("N");
        user.NormalizedUserName = user.UserName.ToUpperInvariant();
        if (activated)
        {
            user.PasswordHash = hasher.HashPassword(user, Pin);
        }

        db.Users.Add(user);
        var roleIds = await db.Roles.Where(r => roleNames.Contains(r.Name!)).Select(r => r.Id).ToListAsync();
        Assert.Equal(roleNames.Length, roleIds.Count);
        foreach (var roleId in roleIds)
        {
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = roleId });
        }

        if (member)
        {
            db.Members.Add(new Member
            {
                MemberCode = "T" + Guid.NewGuid().ToString("N")[..12],
                FullName = user.FullName,
                PhoneNumber = e164,
                Neighborhood = "Merkez",
                UserId = user.Id,
            });
        }

        await db.SaveChangesAsync();
        return new Person(user.Id, nationalId, local, e164);
    }

    protected HttpClient ClientOf(Person person) => Fixture.CreateClient(person.UserId);

    protected async Task<Guid> RoleIdAsync(string roleName)
    {
        await using var scope = Fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<KoopAppDbContext>().Roles.Where(r => r.Name == roleName).Select(r => r.Id).SingleAsync();
    }

    protected async Task<T> WithDbAsync<T>(Func<KoopAppDbContext, Task<T>> action)
    {
        await using var scope = Fixture.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<KoopAppDbContext>());
    }

    protected Task<List<string>> RoleNamesOfAsync(Guid userId) => WithDbAsync(db =>
        (from ur in db.UserRoles where ur.UserId == userId join r in db.Roles on ur.RoleId equals r.Id select r.Name!).ToListAsync());

    protected static async Task<ProblemBody> ProblemOf(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        return new ProblemBody((int)response.StatusCode,
            root.TryGetProperty("title", out var t) ? t.GetString() : null,
            root.TryGetProperty("detail", out var d) ? d.GetString() : null,
            root.TryGetProperty("code", out var c) ? c.GetString() : null);
    }

    protected static Task<HttpResponseMessage> LoginAsync(HttpClient client, Person person, string pin = Pin)
        => client.PostAsJsonAsync("/api/auth/login", new { nationalId = person.NationalId, password = pin });

    protected static async Task<LoginSession> LoginOkAsync(HttpClient client, Person person)
    {
        var response = await LoginAsync(client, person);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginSession>(Web))!;
    }

    /// <summary>Verilen kişiyle (giriş yaparak) oturum açılmış istemci. Sahte saatli sunucularda da çalışır.</summary>
    protected static async Task<HttpClient> SignedInAsync(HttpClient client, Person person)
    {
        var session = await LoginOkAsync(client, person);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.AccessToken);
        return client;
    }

    protected Task<List<AuditLog>> AuditOfAsync(string action, string entityId) => WithDbAsync(db =>
        db.AuditLogs.AsNoTracking().Where(a => a.Action == action && a.EntityId == entityId).OrderBy(a => a.OccurredAtUtc).ToListAsync());

    /// <summary>
    /// "Son Admin" testleri için: <paramref name="keep"/> dışındaki tüm aktif Admin-niteliğindeki kişileri geçici pasifleştirir
    /// (ortak veritabanında önceki testlerin yarattığı Admin'ler de sayılır). Dönen nesne dispose edilince geri alır.
    /// </summary>
    protected async Task<IAsyncDisposable> OnlyAdminAsync(Guid keep)
    {
        var ids = await WithDbAsync(async db =>
        {
            var adminRoleIds = await db.RoleClaims
                .Where(c => c.ClaimType == PermissionClaimTypes.Permission && c.ClaimValue == Permissions.UsersRolesManage)
                .Select(c => c.RoleId).ToListAsync();
            return await db.UserRoles.Where(ur => adminRoleIds.Contains(ur.RoleId) && ur.UserId != keep && db.Users.Any(u => u.Id == ur.UserId && u.IsActive))
                .Select(ur => ur.UserId).Distinct().ToListAsync();
        });

        await SetActiveAsync(ids, false);
        return new AsyncAction(() => SetActiveAsync(ids, true));
    }

    private async Task SetActiveAsync(List<Guid> ids, bool active)
    {
        await using var connection = new NpgsqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand("""UPDATE "Users" SET "IsActive" = @a WHERE "Id" = ANY(@ids)""", connection);
        cmd.Parameters.AddWithValue("a", active);
        cmd.Parameters.AddWithValue("ids", ids.ToArray());
        await cmd.ExecuteNonQueryAsync();
        Fixture.Services.GetRequiredService<PermissionCache>().Invalidate();
    }

    private sealed class AsyncAction(Func<Task> action) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(action());
    }
}
