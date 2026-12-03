using System.Net;
using System.Net.Http.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Features.Users;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Api.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Personel hesabı açma, kullanıcı listesi, pasifleştirme/aktifleştirme.</summary>
[Collection(DatabaseCollection.Name)]
public class AccountLifecycleTests(DatabaseFixture fixture) : UserManagementTestBase(fixture)
{
    private sealed record SetupToken(string PasswordSetupToken);

    private Task<HttpResponseMessage> CreateStaffAsync(HttpClient admin, string nationalId, string phoneLocal, string name = "Yeni Personel")
        => admin.PostAsJsonAsync("/api/users", new { nationalId, fullName = name, phoneNumber = phoneLocal });

    [Fact]
    public async Task CreateStaffAccount_OpensPendingRolelessAccount_StoresTcEncryptedAndHashed_AndPersonSetsOwnPinWithFirstLoginFlow()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        using var client = ClientOf(admin);
        var nationalId = FakeNationalId.Create();
        var phone = FakeNationalId.CreatePhone();
        var phoneE164 = "+90" + phone[1..];

        var response = await CreateStaffAsync(client, nationalId, phone);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<UserListItem>(Web))!;
        Assert.Equal(AccountStatus.PendingActivation, created.AccountStatus);
        Assert.True(created.IsActive);
        Assert.False(created.IsMember);
        Assert.Empty(created.Roles);
        Assert.Equal(KoopApp.Domain.Members.NationalIdValidator.Mask(nationalId), created.NationalIdMasked);

        // Veritabanında TC şifreli + hash'li; açık TC yok.
        await using (var scope = Fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopApp.Api.Infrastructure.Persistence.KoopAppDbContext>();
            var protector = scope.ServiceProvider.GetRequiredService<INationalIdProtector>();
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == created.Id);
            Assert.NotEqual(nationalId, user.NationalIdEncrypted);
            Assert.DoesNotContain(nationalId, user.NationalIdEncrypted!, StringComparison.Ordinal);
            Assert.Equal(protector.ComputeLookupHash(nationalId), user.NationalIdHash);
            Assert.Equal(nationalId, protector.Decrypt(user.NationalIdEncrypted!));
            Assert.Null(user.PasswordHash);
        }

        // Kişi MEVCUT ilk giriş akışıyla (TC + telefon -> SMS kodu -> PIN) hesabını kurar.
        using var anonymous = Fixture.CreateClient();
        await anonymous.PostAsJsonAsync("/api/auth/activation/start", new { nationalId, phoneNumber = phone });
        var verify = await anonymous.PostAsJsonAsync("/api/auth/activation/verify", new { nationalId, phoneNumber = phone, code = Fixture.Sms.LastCodeTo(phoneE164) });
        var token = (await verify.Content.ReadFromJsonAsync<SetupToken>(Web))!;
        var set = await anonymous.PostAsJsonAsync("/api/auth/password/set", new { passwordSetupToken = token.PasswordSetupToken, newPassword = Pin });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/auth/login", new { nationalId, password = Pin })).StatusCode);

        // Audit: kim açtı (Admin); TC ve telefon audit'te YOK.
        var events = await AuditOfAsync(AuditActions.StaffAccountCreated, created.Id.ToString());
        Assert.Equal(admin.UserId, Assert.Single(events).ActorUserId);
        var all = await WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.EntityId == created.Id.ToString()).ToListAsync());
        Assert.DoesNotContain(all, a => (a.NewValues ?? "").Contains(nationalId) || (a.NewValues ?? "").Contains(phone[1..]));
    }

    [Fact]
    public async Task CreateStaffAccount_RejectsDuplicateNationalId_DuplicatePhone_AndInvalidInput()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        using var client = ClientOf(admin);
        var existing = await CreatePersonAsync([Roles.Farmer], member: true);

        var tcDuplicate = await CreateStaffAsync(client, existing.NationalId, FakeNationalId.CreatePhone());
        Assert.Equal(HttpStatusCode.Conflict, tcDuplicate.StatusCode);
        Assert.Equal("national_id_in_use", (await ProblemOf(tcDuplicate)).Code);

        // Telefon başka bir üyeye/hesaba aitse reddedilir (bir telefon tek üyeye ait).
        var phoneDuplicate = await CreateStaffAsync(client, FakeNationalId.Create(), existing.PhoneLocal);
        Assert.Equal(HttpStatusCode.Conflict, phoneDuplicate.StatusCode);
        Assert.Equal("phone_in_use", (await ProblemOf(phoneDuplicate)).Code);

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateStaffAsync(client, "123", FakeNationalId.CreatePhone())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateStaffAsync(client, FakeNationalId.Create(), "12345")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateStaffAsync(client, FakeNationalId.Create(), FakeNationalId.CreatePhone(), name: " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateStaffAsync(client, FakeNationalId.WithBrokenChecksum(FakeNationalId.Create()), FakeNationalId.CreatePhone())).StatusCode);
    }

    [Fact]
    public async Task StaffCanAlsoBeAMember_ExistingMemberGetsStaffRole_OnTheSameAccount()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        using var client = ClientOf(admin);
        var member = await CreatePersonAsync([Roles.Farmer], member: true);

        // Aynı TC ile ikinci hesap AÇILMAZ; kişi listede bulunur ve role eklenir.
        var search = (await client.GetFromJsonAsync<PagedResult<UserListItem>>($"/api/users?search={member.NationalId}", Web))!;
        var found = Assert.Single(search.Items);
        Assert.True(found.IsMember);
        Assert.NotNull(found.MemberCode);

        var assign = await client.PostAsJsonAsync($"/api/users/{found.Id}/roles", new { roleId = await RoleIdAsync(Roles.Cashier) });
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);
        var proposed = (await assign.Content.ReadFromJsonAsync<KoopApp.Api.Features.Users.AssignRole.RoleAssignmentResult>(Web))!;
        Assert.Equal(KoopApp.Api.Features.Users.AssignRole.RoleAssignmentStatus.ProposalCreated, proposed.Status);
        Assert.Equal(1, await WithDbAsync(db => db.Users.CountAsync(u => u.Id == found.Id)));
    }

    [Fact]
    public async Task ExcelImport_RejectsAPhoneThatBelongsToAStaffAccount()
    {
        var staff = await CreatePersonAsync([Roles.Employee]); // üye olmayan personel
        var importer = ClientOf(await CreatePersonAsync([Roles.Accounting]));
        var workbook = new MemberWorkbookBuilder().AddMember(new string(Guid.NewGuid().ToByteArray().Take(6).Select(b => (char)('A' + b % 26)).ToArray()) + "-001", FakeNationalId.Create(), "Yeni Üye", staff.PhoneLocal, "Merkez", "0");
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(workbook.Build());
        file.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "uyeler.xlsx");
        form.Add(new StringContent("2026-11"), "openingBalancePeriod");

        var response = await importer.PostAsync("/api/members/import", form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = (await response.Content.ReadFromJsonAsync<KoopApp.Api.Features.Members.Import.MemberImportReport>(Web))!;
        Assert.False(report.Applied);
        Assert.Contains(report.Rows.Single().Errors, e => e.Contains("üye olmayan başka bir kullanıcıya"));
    }

    [Fact]
    public async Task UserList_ShowsMaskedTcRolesStatusAndPendingProposals_AndNeverThePhone()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var target = await CreatePersonAsync([Roles.Farmer], activated: false, member: true);
        using var client = ClientOf(admin);
        await client.PostAsJsonAsync($"/api/users/{target.UserId}/roles", new { roleId = await RoleIdAsync(Roles.Employee) });

        var raw = await client.GetStringAsync($"/api/users?search={target.NationalId}");

        Assert.DoesNotContain(target.NationalId, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(target.PhoneLocal[1..], raw, StringComparison.Ordinal); // telefon HİÇ gösterilmez
        Assert.DoesNotContain("phone", raw, StringComparison.OrdinalIgnoreCase);
        var item = Assert.Single(System.Text.Json.JsonSerializer.Deserialize<PagedResult<UserListItem>>(raw, Web)!.Items);
        Assert.Equal([Roles.Farmer], item.Roles.Select(r => r.Name));
        Assert.False(item.Roles.Single().IsFinancial);
        Assert.Equal(AccountStatus.PendingActivation, item.AccountStatus);
        Assert.Equal(Roles.Employee, Assert.Single(item.PendingProposals).RoleName);
        Assert.Matches(@"^\d{3}\*{6}\d{2}$", item.NationalIdMasked!);
    }

    [Fact]
    public async Task Deactivation_BlocksLogin_WithTheSameResponseAsAnUnknownTc_RevokesSessions_AndReactivationRestores()
    {
        var board = await CreatePersonAsync([Roles.Board]);
        var target = await CreatePersonAsync([Roles.Farmer], member: true);
        using var anonymous = Fixture.CreateClient();
        var session = await LoginOkAsync(anonymous, target);
        using var boardClient = ClientOf(board);

        var deactivate = await boardClient.PostAsync($"/api/users/{target.UserId}/deactivate", null);

        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        // Giriş yanıtı kayıtsız TC ile BİREBİR aynı (numaralandırma yok).
        var inactiveLogin = await LoginAsync(anonymous, target);
        var unknownLogin = await LoginAsync(anonymous, new Person(Guid.Empty, FakeNationalId.Create(), "", ""));
        Assert.Equal(HttpStatusCode.Unauthorized, inactiveLogin.StatusCode);
        Assert.Equal(await ProblemOf(unknownLogin), await ProblemOf(inactiveLogin));
        // Refresh token iptal.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken })).StatusCode);
        // İzni de kalmaz (aynı access token ile).
        using var targetClient = Fixture.CreateClient(target.UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.GetAsync("/api/members/me")).StatusCode);
        // Üyelik kaydı da pasif.
        Assert.False(await WithDbAsync(db => db.Members.Where(m => m.UserId == target.UserId).Select(m => m.IsActive).SingleAsync()));

        Assert.Equal(HttpStatusCode.OK, (await boardClient.PostAsync($"/api/users/{target.UserId}/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(anonymous, target)).StatusCode);
        Assert.True(await WithDbAsync(db => db.Members.Where(m => m.UserId == target.UserId).Select(m => m.IsActive).SingleAsync()));

        // Audit.
        Assert.Equal(board.UserId, Assert.Single(await AuditOfAsync(AuditActions.UserDeactivated, target.UserId.ToString())).ActorUserId);
        Assert.Equal(board.UserId, Assert.Single(await AuditOfAsync(AuditActions.UserActivated, target.UserId.ToString())).ActorUserId);
    }

    [Fact]
    public async Task Deactivation_IsAllowedForAdminAndBoard_ButNotForEmployee_AndIsIdempotent()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var employee = await CreatePersonAsync([Roles.Employee]);
        var target = await CreatePersonAsync([Roles.Farmer]);
        using var adminClient = ClientOf(admin);
        using var employeeClient = ClientOf(employee);

        Assert.Equal(HttpStatusCode.Forbidden, (await employeeClient.PostAsync($"/api/users/{target.UserId}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/users/{target.UserId}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/users/{target.UserId}/deactivate", null)).StatusCode); // zaten pasif
        Assert.Single(await AuditOfAsync(AuditActions.UserDeactivated, target.UserId.ToString())); // ikinci çağrı yeni kayıt üretmez
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.PostAsync($"/api/users/{Guid.NewGuid()}/deactivate", null)).StatusCode);
    }
}
