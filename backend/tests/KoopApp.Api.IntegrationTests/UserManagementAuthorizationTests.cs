using System.Net;
using System.Net.Http.Json;
using KoopApp.Api.Authorization;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Kullanıcı yönetimi uçlarının izin kapıları: yetkisiz rol her uçta 403, kimliksiz 401, doğru izin kapıyı açar.</summary>
[Collection(DatabaseCollection.Name)]
public class UserManagementAuthorizationTests(DatabaseFixture fixture) : UserManagementTestBase(fixture)
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    // (yöntem, yol, gerekli izin). Liste ucu iki izinden biriyle açılır; ayrıca test edilir.
    public static TheoryData<string, string, string> Endpoints => new()
    {
        { "GET", "/api/users", Permissions.UsersRolesManage },
        { "GET", $"/api/users/{A}", Permissions.UsersRolesManage },
        { "POST", "/api/users", Permissions.UsersRolesManage },
        { "POST", $"/api/users/{A}/roles", Permissions.UsersRolesManage },
        { "DELETE", $"/api/users/{A}/roles/{B}", Permissions.UsersRolesManage },
        { "POST", $"/api/users/{A}/deactivate", Permissions.MembersRecordsDeactivate },
        { "POST", $"/api/users/{A}/activate", Permissions.MembersRecordsDeactivate },
        { "POST", $"/api/users/{A}/phone-change/start", Permissions.MembersPhoneChange },
        { "POST", $"/api/users/{A}/phone-change/verify", Permissions.MembersPhoneChange },
        { "POST", $"/api/role-proposals/{A}/approve", Permissions.UsersRolesApproveFinancial },
        { "POST", $"/api/role-proposals/{A}/reject", Permissions.UsersRolesApproveFinancial },
        { "POST", $"/api/role-proposals/{A}/withdraw", Permissions.UsersRolesManage },
    };

    private static HttpRequestMessage Request(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(new { });
        }

        return request;
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task WithoutToken_Returns401(string method, string path, string _)
    {
        using var client = Fixture.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(method, path))).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task UnauthorizedRole_Returns403_OnEveryEndpoint(string method, string path, string _)
    {
        // Çiftçi hiçbir yönetim iznine sahip değildir.
        using var client = ClientOf(await CreatePersonAsync([Roles.Farmer]));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request(method, path))).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task ExactlyTheRequiredPermission_OpensTheGate(string method, string path, string permission)
    {
        var userId = await Fixture.CreateUserWithPermissionsAsync([permission]);
        using var client = Fixture.CreateClient(userId);

        var status = (await client.SendAsync(Request(method, path))).StatusCode;

        // 400/404/409 olabilir (içerik yok / kayıt yok); önemli olan yetki kapısının geçilmiş olması.
        Assert.NotEqual(HttpStatusCode.Forbidden, status);
        Assert.NotEqual(HttpStatusCode.Unauthorized, status);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task AllOtherPermissionsTogether_DoNotOpenTheGate(string method, string path, string permission)
    {
        // Gerekli izin dışındaki izinlerin tamamı bir arada bile kapıyı açmaz. Test rolü Admin niteliğinde (Users.Roles.Manage) olabileceği
        // için ortak veritabanında "Admin + mali izin" değişmezi bozulmasın (sonraki sunucu açılışları reddederdi) diye mali izinler çıkarılır.
        var others = PermissionCatalog.All.Where(p => p.Name != permission).Select(p => p.Name).ToList();
        if (others.Contains(Permissions.UsersRolesManage))
        {
            others = others.Where(p => !PermissionCatalog.IsFinancial(p)).ToList();
        }

        var userId = await Fixture.CreateUserWithPermissionsAsync(others);
        using var client = Fixture.CreateClient(userId);

        var forbidden = (await client.SendAsync(Request(method, path))).StatusCode == HttpStatusCode.Forbidden;

        Assert.True(forbidden, $"{method} {path}: '{permission}' dışındaki izinlerle kapı açıldı.");
    }

    [Fact]
    public async Task ProposalList_IsOpenedByEitherPermission_AndClosedForOthers()
    {
        foreach (var permission in new[] { Permissions.UsersRolesManage, Permissions.UsersRolesApproveFinancial })
        {
            using var client = Fixture.CreateClient(await Fixture.CreateUserWithPermissionsAsync([permission]));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/role-proposals")).StatusCode);
        }

        using var other = Fixture.CreateClient(await Fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsDeactivate, Permissions.MembersPhoneChange]));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/role-proposals")).StatusCode);
        using var anonymous = Fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/role-proposals")).StatusCode);
    }

    [Fact]
    public async Task DefaultRoles_GetExactlyTheDocumentedAccess()
    {
        var target = await CreatePersonAsync([Roles.Farmer]);

        async Task<HttpStatusCode> Call(string role, string method, string path)
        {
            using var client = ClientOf(await CreatePersonAsync([role]));
            return (await client.SendAsync(Request(method, path))).StatusCode;
        }

        // Admin: rol/kullanıcı yönetimi + pasifleştirme VAR; telefon değiştirme ve mali rol onayı YOK.
        Assert.NotEqual(HttpStatusCode.Forbidden, await Call(Roles.Admin, "GET", "/api/users"));
        Assert.NotEqual(HttpStatusCode.Forbidden, await Call(Roles.Admin, "POST", $"/api/users/{target.UserId}/deactivate"));
        Assert.Equal(HttpStatusCode.Forbidden, await Call(Roles.Admin, "POST", $"/api/users/{target.UserId}/phone-change/start"));
        Assert.Equal(HttpStatusCode.Forbidden, await Call(Roles.Admin, "POST", $"/api/role-proposals/{A}/approve"));

        // Yönetim Kurulu: onay + pasifleştirme VAR; rol atama ve telefon YOK.
        Assert.NotEqual(HttpStatusCode.Forbidden, await Call(Roles.Board, "POST", $"/api/role-proposals/{A}/approve"));
        Assert.NotEqual(HttpStatusCode.Forbidden, await Call(Roles.Board, "POST", $"/api/users/{target.UserId}/deactivate"));
        Assert.Equal(HttpStatusCode.Forbidden, await Call(Roles.Board, "POST", $"/api/users/{target.UserId}/roles"));
        Assert.Equal(HttpStatusCode.Forbidden, await Call(Roles.Board, "POST", $"/api/users/{target.UserId}/phone-change/start"));

        // Çalışan ve Muhasebe: telefon VAR; pasifleştirme ve rol yönetimi YOK.
        foreach (var role in new[] { Roles.Employee, Roles.Accounting })
        {
            Assert.NotEqual(HttpStatusCode.Forbidden, await Call(role, "POST", $"/api/users/{target.UserId}/phone-change/verify"));
            Assert.Equal(HttpStatusCode.Forbidden, await Call(role, "POST", $"/api/users/{target.UserId}/deactivate"));
            Assert.Equal(HttpStatusCode.Forbidden, await Call(role, "GET", "/api/users"));
        }

        // Kasiyer: hiçbirine yetkisi yok.
        Assert.Equal(HttpStatusCode.Forbidden, await Call(Roles.Cashier, "GET", "/api/users"));
        Assert.Equal(HttpStatusCode.Forbidden, await Call(Roles.Cashier, "POST", $"/api/users/{target.UserId}/phone-change/start"));
    }
}
