using System.Net;
using System.Net.Http.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Features.Users;
using KoopApp.Api.Features.Users.AssignRole;
using KoopApp.Api.Features.Users.RoleProposals;
using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Rol atama/kaldırma, mali rol önerisi + Yönetim Kurulu onayı, Admin–mali birleşim yasağı, son Admin (belge, ilke 8 ve 9).</summary>
[Collection(DatabaseCollection.Name)]
public class RoleManagementTests(DatabaseFixture fixture) : UserManagementTestBase(fixture)
{
    private async Task<RoleAssignmentResult> AssignOkAsync(HttpClient admin, Guid userId, string roleName)
    {
        var response = await admin.PostAsJsonAsync($"/api/users/{userId}/roles", new { roleId = await RoleIdAsync(roleName) });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RoleAssignmentResult>(Web))!;
    }

    private async Task<HttpResponseMessage> AssignAsync(HttpClient admin, Guid userId, string roleName)
        => await admin.PostAsJsonAsync($"/api/users/{userId}/roles", new { roleId = await RoleIdAsync(roleName) });

    private static async Task<UserListItem> GetUserAsync(HttpClient admin, Guid userId)
        => (await admin.GetFromJsonAsync<UserListItem>($"/api/users/{userId}", Web))!;

    [Fact]
    public async Task NonFinancialRole_IsAssignedDirectly_AndAudited()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var target = await CreatePersonAsync([]);
        using var client = ClientOf(admin);

        var result = await AssignOkAsync(client, target.UserId, Roles.Farmer);

        Assert.Equal(RoleAssignmentStatus.Assigned, result.Status);
        Assert.Null(result.ProposalId);
        Assert.Equal([Roles.Farmer], await RoleNamesOfAsync(target.UserId));
        var audit = Assert.Single(await AuditOfAsync(AuditActions.RoleAssigned, target.UserId.ToString()));
        Assert.Equal(admin.UserId, audit.ActorUserId);
        Assert.Equal(AuditCategory.Technical, audit.Category);
    }

    [Fact]
    public async Task AdminCanOnlyPropose_FinancialRole_AndBoardApprovalApplies_WithFullAuditTrail()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var board = await CreatePersonAsync([Roles.Board]);
        var target = await CreatePersonAsync([Roles.Farmer]);
        using var adminClient = ClientOf(admin);
        using var boardClient = ClientOf(board);

        // Admin yalnızca ÖNERİR: rol uygulanmaz.
        var proposed = await AssignOkAsync(adminClient, target.UserId, Roles.Accounting);
        Assert.Equal(RoleAssignmentStatus.ProposalCreated, proposed.Status);
        var proposalId = proposed.ProposalId!.Value;
        Assert.Equal([Roles.Farmer], await RoleNamesOfAsync(target.UserId));
        var pending = Assert.Single((await GetUserAsync(adminClient, target.UserId)).PendingProposals);
        Assert.Equal(proposalId, pending.ProposalId);
        Assert.Equal(Roles.Accounting, pending.RoleName);

        // Admin onaylayamaz (belge: onay yalnızca Yönetim Kurulu).
        Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.PostAsync($"/api/role-proposals/{proposalId}/approve", null)).StatusCode);
        Assert.Equal([Roles.Farmer], await RoleNamesOfAsync(target.UserId));

        // Kurul onaylayınca uygulanır.
        Assert.Equal(HttpStatusCode.NoContent, (await boardClient.PostAsync($"/api/role-proposals/{proposalId}/approve", null)).StatusCode);
        Assert.Equal([Roles.Accounting, Roles.Farmer], (await RoleNamesOfAsync(target.UserId)).Order().ToList());
        Assert.Empty((await GetUserAsync(adminClient, target.UserId)).PendingProposals);

        // Kalıcı kayıt: kim önerdi, kim onayladı, ne zaman, durum.
        var row = await WithDbAsync(db => db.RoleAssignmentProposals.AsNoTracking().SingleAsync(p => p.Id == proposalId));
        Assert.Equal(ProposalStatus.Approved, row.Status);
        Assert.Equal(admin.UserId, row.ProposedByUserId);
        Assert.Equal(board.UserId, row.DecidedByUserId);
        Assert.NotNull(row.DecidedAtUtc);

        // Audit: öneri (Admin), onay (Kurul).
        Assert.Equal(admin.UserId, Assert.Single(await AuditOfAsync(AuditActions.RoleProposed, proposalId.ToString())).ActorUserId);
        Assert.Equal(board.UserId, Assert.Single(await AuditOfAsync(AuditActions.RoleProposalApproved, proposalId.ToString())).ActorUserId);

        // Onaylanmış öneri tekrar karara bağlanamaz.
        var again = await boardClient.PostAsync($"/api/role-proposals/{proposalId}/reject", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("proposal_not_pending", (await ProblemOf(again)).Code);
    }

    [Fact]
    public async Task BoardCanReject_AdminCanWithdraw_NeitherAppliesTheRole_BothAreAudited()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var board = await CreatePersonAsync([Roles.Board]);
        var target = await CreatePersonAsync([]);
        using var adminClient = ClientOf(admin);
        using var boardClient = ClientOf(board);

        var toReject = (await AssignOkAsync(adminClient, target.UserId, Roles.Employee)).ProposalId!.Value;
        Assert.Equal(HttpStatusCode.NoContent, (await boardClient.PostAsync($"/api/role-proposals/{toReject}/reject", null)).StatusCode);

        var toWithdraw = (await AssignOkAsync(adminClient, target.UserId, Roles.Employee)).ProposalId!.Value; // reddedilmiş olan yenisini engellemez
        Assert.Equal(HttpStatusCode.Forbidden, (await boardClient.PostAsync($"/api/role-proposals/{toWithdraw}/withdraw", null)).StatusCode); // geri çekme Admin'in
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsync($"/api/role-proposals/{toWithdraw}/withdraw", null)).StatusCode);

        Assert.Empty(await RoleNamesOfAsync(target.UserId));
        var statuses = await WithDbAsync(db => db.RoleAssignmentProposals.AsNoTracking().Where(p => p.TargetUserId == target.UserId)
            .ToDictionaryAsync(p => p.Id, p => new { p.Status, p.DecidedByUserId }));
        Assert.Equal(ProposalStatus.Rejected, statuses[toReject].Status);
        Assert.Equal(board.UserId, statuses[toReject].DecidedByUserId);
        Assert.Equal(ProposalStatus.Withdrawn, statuses[toWithdraw].Status);
        Assert.Equal(admin.UserId, statuses[toWithdraw].DecidedByUserId);
        Assert.Equal(board.UserId, Assert.Single(await AuditOfAsync(AuditActions.RoleProposalRejected, toReject.ToString())).ActorUserId);
        Assert.Equal(admin.UserId, Assert.Single(await AuditOfAsync(AuditActions.RoleProposalWithdrawn, toWithdraw.ToString())).ActorUserId);
    }

    [Fact]
    public async Task DuplicatePendingProposal_AndAlreadyAssignedRole_AreConflicts()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var target = await CreatePersonAsync([Roles.Cashier]);
        using var client = ClientOf(admin);

        Assert.Equal(HttpStatusCode.OK, (await AssignAsync(client, target.UserId, Roles.Accounting)).StatusCode);
        var duplicate = await AssignAsync(client, target.UserId, Roles.Accounting);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("proposal_exists", (await ProblemOf(duplicate)).Code);

        var already = await AssignAsync(client, target.UserId, Roles.Cashier);
        Assert.Equal(HttpStatusCode.Conflict, already.StatusCode);
        Assert.Equal("role_already_assigned", (await ProblemOf(already)).Code);
    }

    [Fact]
    public async Task AdminRole_CannotBeCombinedWithFinancialRole_AtProposalTime_AndOnDirectAssignment()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        using var client = ClientOf(admin);

        // Admin rolü olan kişiye mali rol ÖNERİLEMEZ.
        var adminHolder = await CreatePersonAsync([Roles.Admin]);
        var proposal = await AssignAsync(client, adminHolder.UserId, Roles.Accounting);
        Assert.Equal(HttpStatusCode.Conflict, proposal.StatusCode);
        Assert.Equal("admin_financial_conflict", (await ProblemOf(proposal)).Code);
        Assert.Empty(await WithDbAsync(db => db.RoleAssignmentProposals.Where(p => p.TargetUserId == adminHolder.UserId).ToListAsync()));

        // Mali rolü olan kişiye Admin rolü VERİLEMEZ.
        var financialHolder = await CreatePersonAsync([Roles.Employee]);
        var direct = await AssignAsync(client, financialHolder.UserId, Roles.Admin);
        Assert.Equal(HttpStatusCode.Conflict, direct.StatusCode);
        Assert.Equal("admin_financial_conflict", (await ProblemOf(direct)).Code);
        Assert.Equal([Roles.Employee], await RoleNamesOfAsync(financialHolder.UserId));
    }

    [Fact]
    public async Task AdminCannotProposeFinancialRole_ForThemselves()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        using var client = ClientOf(admin);

        var response = await AssignAsync(client, admin.UserId, Roles.Board);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("admin_financial_conflict", (await ProblemOf(response)).Code);
        Assert.Empty(await WithDbAsync(db => db.RoleAssignmentProposals.Where(p => p.TargetUserId == admin.UserId).ToListAsync()));
    }

    [Fact]
    public async Task Approval_IsRejected_WhenTargetBecameAdminWhileProposalWasPending()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var board = await CreatePersonAsync([Roles.Board]);
        var target = await CreatePersonAsync([Roles.Farmer]);
        using var adminClient = ClientOf(admin);
        using var boardClient = ClientOf(board);

        // 1) Öneri yapılır (kişi henüz Admin değil). 2) Bekleyen önerinin üstünden kişiye Admin rolü verilir. 3) Kurul onaylamaya çalışır.
        var proposalId = (await AssignOkAsync(adminClient, target.UserId, Roles.Accounting)).ProposalId!.Value;
        Assert.Equal(RoleAssignmentStatus.Assigned, (await AssignOkAsync(adminClient, target.UserId, Roles.Admin)).Status);

        var approve = await boardClient.PostAsync($"/api/role-proposals/{proposalId}/approve", null);

        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
        Assert.Equal("admin_financial_conflict", (await ProblemOf(approve)).Code);
        Assert.DoesNotContain(Roles.Accounting, await RoleNamesOfAsync(target.UserId));
        // Öneri beklemede kalır: Kurul reddedebilir ya da Admin geri çekebilir.
        Assert.Equal(ProposalStatus.Pending, await WithDbAsync(db => db.RoleAssignmentProposals.Where(p => p.Id == proposalId).Select(p => p.Status).SingleAsync()));
        Assert.Equal(HttpStatusCode.NoContent, (await boardClient.PostAsync($"/api/role-proposals/{proposalId}/reject", null)).StatusCode);
    }

    [Fact]
    public async Task FinancialRoleRemoval_NeedsNoApproval_RevokesRefreshTokens_AndTakesEffectImmediately()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var target = await CreatePersonAsync([Roles.Accounting, Roles.Farmer]);
        using var adminClient = ClientOf(admin);
        using var login = Fixture.CreateClient();
        var session = await LoginOkAsync(login, target); // gerçek bir refresh token
        using var targetClient = Fixture.CreateClient(target.UserId);

        Assert.Equal(HttpStatusCode.OK, (await targetClient.GetAsync("/api/members")).StatusCode); // Accounting: Members.Records.View.All

        var removal = await adminClient.DeleteAsync($"/api/users/{target.UserId}/roles/{await RoleIdAsync(Roles.Accounting)}");

        Assert.Equal(HttpStatusCode.NoContent, removal.StatusCode); // öneri/onay yok
        Assert.Equal([Roles.Farmer], await RoleNamesOfAsync(target.UserId));
        // Aynı access token (JWT'de izin yok; izinler her istekte veritabanından çözülür): gecikme YOK.
        Assert.Equal(HttpStatusCode.Forbidden, (await targetClient.GetAsync("/api/members")).StatusCode);
        // Refresh token iptal: yeni access token alınamaz.
        Assert.Equal(HttpStatusCode.Unauthorized, (await login.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken })).StatusCode);
        Assert.Equal(admin.UserId, Assert.Single(await AuditOfAsync(AuditActions.RoleRemoved, target.UserId.ToString())).ActorUserId);
    }

    [Fact]
    public async Task LastActiveAdmin_CannotLoseAdminRole_OrBeDeactivated()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        await using var _ = await OnlyAdminAsync(admin.UserId);
        using var client = ClientOf(admin);
        var adminRoleId = await RoleIdAsync(Roles.Admin);

        var removal = await client.DeleteAsync($"/api/users/{admin.UserId}/roles/{adminRoleId}");
        Assert.Equal(HttpStatusCode.Conflict, removal.StatusCode);
        Assert.Equal("last_admin", (await ProblemOf(removal)).Code);

        var deactivation = await client.PostAsync($"/api/users/{admin.UserId}/deactivate", null);
        Assert.Equal(HttpStatusCode.Conflict, deactivation.StatusCode);
        Assert.Equal("last_admin", (await ProblemOf(deactivation)).Code);
        Assert.Contains(Roles.Admin, await RoleNamesOfAsync(admin.UserId));
        Assert.True(await WithDbAsync(db => db.Users.Where(u => u.Id == admin.UserId).Select(u => u.IsActive).SingleAsync()));
    }

    [Fact]
    public async Task WithASecondActiveAdmin_AdminRoleCanBeRemoved_AndTheOtherBecomesTheLast()
    {
        var first = await CreatePersonAsync([Roles.Admin]);
        var second = await CreatePersonAsync([Roles.Admin]);
        await using var _ = await OnlyAdminAsync(first.UserId);
        // OnlyAdmin ikincisini pasifleştirdi; ikinciyi yeniden aktifleştirip iki aktif Admin kuruyoruz.
        await WithDbAsync(async db => await db.Users.Where(u => u.Id == second.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, true)));
        using var client = ClientOf(first);
        var adminRoleId = await RoleIdAsync(Roles.Admin);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/users/{second.UserId}/roles/{adminRoleId}")).StatusCode);

        // Artık first tek aktif Admin: kendi rolünü kaldıramaz.
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/users/{first.UserId}/roles/{adminRoleId}")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentAdminRemovals_NeverLeaveTheSystemWithoutAnActiveAdmin()
    {
        var first = await CreatePersonAsync([Roles.Admin]);
        var second = await CreatePersonAsync([Roles.Admin]);
        await using var _ = await OnlyAdminAsync(first.UserId);
        await WithDbAsync(async db => await db.Users.Where(u => u.Id == second.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, true)));
        var adminRoleId = await RoleIdAsync(Roles.Admin);
        using var c1 = ClientOf(first);
        using var c2 = ClientOf(second);

        // İki Admin aynı anda birbirinin Admin rolünü kaldırır. Kilit sayesinde işlemler sıralanır: yalnızca biri başarılır;
        // diğeri ya 409 (son Admin) ya da (rolü zaten kalktığı için yetkisi düştüğünden) 403 alır. Her halükârda bir Admin kalır.
        var results = await Task.WhenAll(
            c1.DeleteAsync($"/api/users/{second.UserId}/roles/{adminRoleId}"),
            c2.DeleteAsync($"/api/users/{first.UserId}/roles/{adminRoleId}"));

        var codes = string.Join(",", results.Select(r => (int)r.StatusCode));
        Assert.True(results.Count(r => r.StatusCode == HttpStatusCode.NoContent) == 1, codes);
        Assert.Contains(results, r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden);
        var remaining = await WithDbAsync(db => db.UserRoles.CountAsync(ur => ur.RoleId == adminRoleId && (ur.UserId == first.UserId || ur.UserId == second.UserId)));
        Assert.Equal(1, remaining);
    }

    [Fact]
    public async Task SelfRoleManagement_IsNotBlocked_ExceptForAdminFinancialCombination()
    {
        // İlke 4: kişi kendi rolleriyle de işlem yapabilir (engelleme yok). Admin kendine Çiftçi rolü verebilir...
        var admin = await CreatePersonAsync([Roles.Admin]);
        using var client = ClientOf(admin);

        Assert.Equal(RoleAssignmentStatus.Assigned, (await AssignOkAsync(client, admin.UserId, Roles.Farmer)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/users/{admin.UserId}/roles/{await RoleIdAsync(Roles.Farmer)}")).StatusCode);
    }

    [Fact]
    public async Task RoleListing_ExposesFinancialAndAdminFlags_FromPermissionContent()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        using var client = ClientOf(admin);

        var roles = (await client.GetFromJsonAsync<List<KoopApp.Api.Features.Access.ListRoles.RoleResponse>>("/api/roles", Web))!;

        Assert.Equal(
            new[] { Roles.Employee, Roles.Cashier, Roles.Accounting, Roles.Board }.Order(),
            roles.Where(r => r.IsFinancial && !r.Name.StartsWith("TestRole-", StringComparison.Ordinal)).Select(r => r.Name).Order());
        Assert.True(roles.Single(r => r.Name == Roles.Admin).IsAdmin);
        Assert.False(roles.Single(r => r.Name == Roles.Farmer).IsFinancial);
    }

    [Fact]
    public async Task ProposalList_IsVisibleToBoardAndAdmin_ButNotToOthers()
    {
        var admin = await CreatePersonAsync([Roles.Admin]);
        var board = await CreatePersonAsync([Roles.Board]);
        var employee = await CreatePersonAsync([Roles.Employee]);
        var target = await CreatePersonAsync([Roles.Farmer]);
        using var adminClient = ClientOf(admin);
        var proposalId = (await AssignOkAsync(adminClient, target.UserId, Roles.Cashier)).ProposalId!.Value;

        foreach (var viewer in new[] { admin, board })
        {
            using var c = ClientOf(viewer);
            var page = (await c.GetFromJsonAsync<PagedResult<RoleProposalItem>>("/api/role-proposals?status=Pending&pageSize=100", Web))!;
            var item = page.Items.Single(i => i.Id == proposalId);
            Assert.Equal(target.UserId, item.TargetUserId);
            Assert.Equal(Roles.Cashier, item.RoleName);
            Assert.Equal(admin.UserId, item.ProposedByUserId);
            Assert.Contains("******", item.TargetNationalIdMasked ?? string.Empty, StringComparison.Ordinal); // TC maskeli
        }

        using var employeeClient = ClientOf(employee);
        Assert.Equal(HttpStatusCode.Forbidden, (await employeeClient.GetAsync("/api/role-proposals")).StatusCode);
    }
}
