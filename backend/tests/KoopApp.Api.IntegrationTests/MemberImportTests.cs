using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Api.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class MemberImportTests(DatabaseFixture fixture)
{
    private const string Period = "2026-11";

    private sealed record RowDto(int RowNumber, string? MemberCode, string Status, string[] Errors, string[] Warnings);

    private sealed record SummaryDto(int TotalRows, int Create, int Update, int Unchanged, int Error, int WarningCount);

    private sealed record ReportDto(bool Applied, string OpeningBalancePeriod, SummaryDto Summary, RowDto[] Rows);

    private static readonly Random Rng = new();

    // Benzersiz üye kodu (testler aynı veritabanını paylaşır): 6 rastgele harf + "-001".
    private static string NewCode()
    {
        lock (Rng)
        {
            return new string(Enumerable.Range(0, 6).Select(_ => (char)('A' + Rng.Next(26))).ToArray()) + "-001";
        }
    }

    private async Task<HttpClient> ImporterAsync(IEnumerable<KeyValuePair<string, string?>>? config = null)
    {
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsImport]);
        return config is null ? fixture.CreateClient(userId) : fixture.CreateClientWithConfiguration(config, userId);
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string path, MemberWorkbookBuilder workbook, string period = Period, string fileName = "uyeler.xlsx")
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(workbook.Build());
        file.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", fileName);
        form.Add(new StringContent(period), "openingBalancePeriod");
        return await client.PostAsync(path, form);
    }

    private static async Task<ReportDto> ReportAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ReportDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
    }

    private static MemberWorkbookBuilder OneMember(string code, string nationalId, string phone, string name = "Deneme Kişi", string balance = "100")
        => new MemberWorkbookBuilder().AddMember(code, nationalId, name, phone, "Merkez", balance);

    private async Task<T> WithDbAsync<T>(Func<KoopAppDbContext, Task<T>> action)
    {
        await using var scope = fixture.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<KoopAppDbContext>());
    }

    [Fact]
    public async Task Preview_WritesNothing_ButReportsCreate()
    {
        using var client = await ImporterAsync();
        var code = NewCode();
        var summaryLogsBefore = await WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.MembersImported));

        var report = await ReportAsync(await PostAsync(client, "/api/members/import/preview",
            OneMember(code, FakeNationalId.Create(), FakeNationalId.CreatePhone())));

        Assert.False(report.Applied);
        Assert.Equal(1, report.Summary.Create);
        Assert.Equal("Create", Assert.Single(report.Rows).Status);
        Assert.False(await WithDbAsync(db => db.Members.AnyAsync(m => m.MemberCode == code)));
        Assert.False(await WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == code)));
        // Önizleme özet audit olayı da yazmaz.
        Assert.Equal(summaryLogsBefore, await WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.MembersImported)));
    }

    [Fact]
    public async Task Import_CreatesMember_User_FarmerRole_OpeningBalance_AndSummaryAudit()
    {
        var importerId = await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsImport]);
        using var client = fixture.CreateClient(importerId);
        var code = NewCode();
        var tc = FakeNationalId.Create();
        var phone = FakeNationalId.CreatePhone();

        var report = await ReportAsync(await PostAsync(client, "/api/members/import",
            OneMember(code, tc, phone, "Deneme Kişi", "1250,50")));

        Assert.True(report.Applied);
        Assert.Equal(1, report.Summary.Create);

        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        var member = await db.Members.Include(m => m.User).SingleAsync(m => m.MemberCode == code);
        Assert.Equal("+9" + phone, member.PhoneNumber);
        Assert.Equal(AccountStatus.PendingActivation, member.User!.AccountStatus);
        Assert.True(member.User.IsActive);
        Assert.Null(member.User.PasswordHash); // şifresiz hesap

        var roleName = await (from ur in db.UserRoles
                              join r in db.Roles on ur.RoleId equals r.Id
                              where ur.UserId == member.UserId
                              select r.Name).SingleAsync();
        Assert.Equal(Roles.Farmer, roleName);

        var balance = await db.MemberOpeningBalances.SingleAsync(b => b.MemberId == member.Id);
        Assert.Equal(1250.50m, balance.Amount);
        Assert.Equal(new DateOnly(2026, 11, 1), balance.AsOfPeriod);
        Assert.Equal("ExcelImport", balance.Source);

        // Audit: kim yaptı, açılış bakiyesi Financial, özet olay var.
        var balanceLog = await db.AuditLogs.SingleAsync(a => a.EntityType == nameof(MemberOpeningBalance) && a.EntityId == balance.Id.ToString());
        Assert.Equal(AuditCategory.Financial, balanceLog.Category);
        Assert.Equal(importerId, balanceLog.ActorUserId);

        var memberLog = await db.AuditLogs.SingleAsync(a => a.EntityType == nameof(Member) && a.EntityId == member.Id.ToString());
        Assert.Equal(AuditCategory.Technical, memberLog.Category);
        Assert.Equal(importerId, memberLog.ActorUserId);
        using var json = JsonDocument.Parse(memberLog.NewValues!);
        Assert.False(json.RootElement.TryGetProperty("NationalIdEncrypted", out _));
        Assert.False(json.RootElement.TryGetProperty("NationalIdHash", out _));

        var summaryLogs = await db.AuditLogs
            .Where(a => a.Action == AuditActions.MembersImported && a.ActorUserId == importerId).ToListAsync();
        var summary = Assert.Single(summaryLogs);
        Assert.Equal("MemberImport", summary.EntityType);
        using var summaryJson = JsonDocument.Parse(summary.NewValues!);
        Assert.Equal(1, summaryJson.RootElement.GetProperty("Create").GetInt32());
        Assert.Equal(Period, summaryJson.RootElement.GetProperty("OpeningBalancePeriod").GetString());
    }

    [Fact]
    public async Task NationalId_IsNeverStoredInPlainText_AndIsFoundByHash()
    {
        using var client = await ImporterAsync();
        var code = NewCode();
        var tc = FakeNationalId.Create();
        await ReportAsync(await PostAsync(client, "/api/members/import", OneMember(code, tc, FakeNationalId.CreatePhone())));

        // Ham SQL: Members satırının tamamı ve tüm audit kayıtları açık TC içermemeli.
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();

        await using (var cmd = new NpgsqlCommand("""select m::text from "Members" m where m."MemberCode" = @code""", connection))
        {
            cmd.Parameters.AddWithValue("code", code);
            var rowText = (string)(await cmd.ExecuteScalarAsync())!;
            Assert.DoesNotContain(tc, rowText);
        }

        await using (var cmd = new NpgsqlCommand("""select count(*) from "AuditLogs" where "NewValues"::text like @p or "OldValues"::text like @p""", connection))
        {
            cmd.Parameters.AddWithValue("p", $"%{tc}%");
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        }

        // Hash ile bulunur; şifre çözme doğru değeri verir.
        await using var scope = fixture.CreateScope();
        var protector = scope.ServiceProvider.GetRequiredService<INationalIdProtector>();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        var hash = protector.ComputeLookupHash(tc);
        // TC artık kullanıcı seviyesinde saklanır (üyenin hesabında).
        var member = await db.Members.Include(m => m.User).SingleAsync(m => m.User!.NationalIdHash == hash);
        Assert.Equal(code, member.MemberCode);
        Assert.Equal(tc, protector.Decrypt(member.User!.NationalIdEncrypted!));
        Assert.NotEqual(tc, member.User.NationalIdEncrypted);
        Assert.NotEqual(hash, protector.ComputeLookupHash(FakeNationalId.Create()));
    }

    [Fact]
    public async Task SecondUpload_IsUnchanged_AndChangedPhoneIsUpdate_BalanceIsNeverOverwritten()
    {
        using var client = await ImporterAsync();
        var code = NewCode();
        var tc = FakeNationalId.Create();
        var phone = FakeNationalId.CreatePhone();
        await ReportAsync(await PostAsync(client, "/api/members/import", OneMember(code, tc, phone, balance: "100")));

        var again = await ReportAsync(await PostAsync(client, "/api/members/import", OneMember(code, tc, phone, balance: "100")));
        Assert.True(again.Applied);
        Assert.Equal(1, again.Summary.Unchanged);
        Assert.Equal("Unchanged", again.Rows.Single().Status);

        var newPhone = FakeNationalId.CreatePhone();
        var changed = await ReportAsync(await PostAsync(client, "/api/members/import", OneMember(code, tc, newPhone, name: "Yeni Ad", balance: "999")));
        Assert.Equal(1, changed.Summary.Update);
        var row = changed.Rows.Single();
        Assert.Equal("Update", row.Status);
        Assert.Contains(row.Warnings, w => w.Contains("açılış bakiyesi içe aktarmayla değiştirilmez"));
        Assert.DoesNotContain(row.Warnings, w => w.Any(char.IsAsciiDigit)); // tutar yazılmaz

        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
        var member = await db.Members.Include(m => m.User).SingleAsync(m => m.MemberCode == code);
        Assert.Equal("+9" + newPhone, member.PhoneNumber);
        Assert.Equal("Yeni Ad", member.FullName);
        Assert.Equal("+9" + newPhone, member.User!.PhoneNumber); // hesap üyeyle tutarlı
        Assert.Equal(100m, (await db.MemberOpeningBalances.SingleAsync(b => b.MemberId == member.Id)).Amount);
        Assert.Equal(1, await db.Members.CountAsync(m => m.MemberCode == code));
    }

    [Fact]
    public async Task AnyErrorRow_WritesNothing_NotEvenTheValidRows()
    {
        using var client = await ImporterAsync();
        var goodCode = NewCode();
        var badCode = NewCode();
        var workbook = new MemberWorkbookBuilder()
            .AddMember(goodCode, FakeNationalId.Create(), "Deneme Bir", FakeNationalId.CreatePhone())
            .AddMember(badCode, "123", "Deneme İki", FakeNationalId.CreatePhone());

        var report = await ReportAsync(await PostAsync(client, "/api/members/import", workbook));

        Assert.False(report.Applied);
        Assert.Equal(1, report.Summary.Create);
        Assert.Equal(1, report.Summary.Error);
        Assert.Equal("Error", report.Rows.Single(r => r.MemberCode == badCode).Status);
        Assert.False(await WithDbAsync(db => db.Members.AnyAsync(m => m.MemberCode == goodCode)));
        Assert.False(await WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == goodCode)));
    }

    [Fact]
    public async Task ExistingCodeWithDifferentNationalId_IsError()
    {
        using var client = await ImporterAsync();
        var code = NewCode();
        var phone = FakeNationalId.CreatePhone();
        await ReportAsync(await PostAsync(client, "/api/members/import", OneMember(code, FakeNationalId.Create(), phone)));

        var otherTc = FakeNationalId.Create();
        var report = await ReportAsync(await PostAsync(client, "/api/members/import", OneMember(code, otherTc, phone)));

        Assert.False(report.Applied);
        var row = Assert.Single(report.Rows);
        Assert.Equal("Error", row.Status);
        Assert.Contains(row.Errors, e => e.Contains("farklı"));
        Assert.DoesNotContain(row.Errors, e => e.Contains(otherTc)); // yalnızca maskeli
    }

    [Fact]
    public async Task NationalIdOrPhone_OfAnotherMember_IsError()
    {
        using var client = await ImporterAsync();
        var firstCode = NewCode();
        var tc = FakeNationalId.Create();
        var phone = FakeNationalId.CreatePhone();
        await ReportAsync(await PostAsync(client, "/api/members/import", OneMember(firstCode, tc, phone)));

        var workbook = new MemberWorkbookBuilder()
            .AddMember(NewCode(), tc, "Deneme Bir", FakeNationalId.CreatePhone())   // aynı TC
            .AddMember(NewCode(), FakeNationalId.Create(), "Deneme İki", phone);    // aynı telefon
        var report = await ReportAsync(await PostAsync(client, "/api/members/import", workbook));

        Assert.False(report.Applied);
        Assert.Contains(report.Rows[0].Errors, e => e.Contains("başka bir üye koduna") && e.Contains(firstCode));
        Assert.Contains(report.Rows[1].Errors, e => e.Contains("Cep telefonu") && e.Contains(firstCode));
    }

    [Fact]
    public async Task DuplicatesInsideFile_AreErrors()
    {
        using var client = await ImporterAsync();
        var code = NewCode();
        var tc = FakeNationalId.Create();
        var phone = FakeNationalId.CreatePhone();
        var workbook = new MemberWorkbookBuilder()
            .AddMember(code, tc, "Deneme Bir", phone)
            .AddMember(code, FakeNationalId.Create(), "Deneme İki", FakeNationalId.CreatePhone())      // aynı üye kodu
            .AddMember(NewCode(), tc, "Deneme Üç", FakeNationalId.CreatePhone())                         // aynı TC
            .AddMember(NewCode(), FakeNationalId.Create(), "Deneme Dört", "+90 " + phone[1..]);          // aynı telefon (farklı yazım)

        var report = await ReportAsync(await PostAsync(client, "/api/members/import/preview", workbook));

        Assert.Equal(["Create", "Error", "Error", "Error"], report.Rows.Select(r => r.Status));
        Assert.Contains(report.Rows[1].Errors, e => e.Contains("Üye kodu dosyada tekrar"));
        Assert.Contains(report.Rows[2].Errors, e => e.Contains("TC kimlik no dosyada tekrar"));
        Assert.Contains(report.Rows[3].Errors, e => e.Contains("Cep telefonu dosyada tekrar"));
    }

    [Fact]
    public async Task ChecksumFlagOff_ImportsWithWarning_ButFlagOnRejects()
    {
        var code = NewCode();
        var broken = FakeNationalId.WithBrokenChecksum(FakeNationalId.Create());
        var workbook = OneMember(code, broken, FakeNationalId.CreatePhone());

        using var strict = await ImporterAsync();
        var rejected = await ReportAsync(await PostAsync(strict, "/api/members/import/preview", workbook));
        Assert.Equal(1, rejected.Summary.Error);

        using var lenient = await ImporterAsync([new("MemberImport:ValidateNationalIdChecksum", "false")]);
        var accepted = await ReportAsync(await PostAsync(lenient, "/api/members/import", workbook));

        Assert.True(accepted.Applied);
        Assert.Equal(1, accepted.Summary.Create);
        Assert.Equal(1, accepted.Summary.WarningCount);
        var warning = Assert.Single(accepted.Rows.Single().Warnings);
        Assert.DoesNotContain(broken, warning);
        Assert.True(await WithDbAsync(db => db.Members.AnyAsync(m => m.MemberCode == code)));
    }

    [Fact]
    public async Task Import_Rejects_NonXlsx_BadPeriod_AndMissingHeaders()
    {
        using var client = await ImporterAsync();
        var workbook = OneMember(NewCode(), FakeNationalId.Create(), FakeNationalId.CreatePhone());

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, "/api/members/import", workbook, fileName: "uyeler.csv")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, "/api/members/import", workbook, period: "2026/11")).StatusCode);

        var missing = new MemberWorkbookBuilder { Headers = ["Üye Kodu", "Adı Soyadı"] }.Add("CFT-001", "Deneme");
        var response = await PostAsync(client, "/api/members/import", missing);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("eksik", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Import_Requires_Authentication_AndPermission()
    {
        var workbook = OneMember(NewCode(), FakeNationalId.Create(), FakeNationalId.CreatePhone());

        using var anonymous = fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(anonymous, "/api/members/import", workbook)).StatusCode);

        using var noPermission = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsViewAll]));
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(noPermission, "/api/members/import", workbook)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(noPermission, "/api/members/import/preview", workbook)).StatusCode);
    }

    [Fact]
    public async Task ListMembers_ViewAll_ShowsMaskedFullData_ViewBasic_ShowsOnlyNameAndCode_Otherwise403()
    {
        using var importer = await ImporterAsync();
        var code = NewCode();
        var tc = FakeNationalId.Create();
        var phone = FakeNationalId.CreatePhone();
        await ReportAsync(await PostAsync(importer, "/api/members/import", OneMember(code, tc, phone, "Deneme Kişi")));

        using var all = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsViewAll]));
        using var basic = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsViewBasic]));
        using var none = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewAll]));
        using var anonymous = fixture.CreateClient();

        var fullBody = await all.GetStringAsync($"/api/members?search={code}");
        using (var json = JsonDocument.Parse(fullBody))
        {
            Assert.Equal(1, json.RootElement.GetProperty("totalCount").GetInt32());
            var item = json.RootElement.GetProperty("items")[0];
            Assert.Equal(code, item.GetProperty("memberCode").GetString());
            Assert.Equal(tc[..3] + "******" + tc[9..], item.GetProperty("nationalIdMasked").GetString());
            Assert.Equal("+9" + phone, item.GetProperty("phoneNumber").GetString());
            Assert.Equal("PendingActivation", item.GetProperty("accountStatus").GetString());
            Assert.True(item.GetProperty("isActive").GetBoolean());
        }

        Assert.DoesNotContain(tc, fullBody); // açık TC hiçbir yanıtta yok

        var basicBody = await basic.GetStringAsync($"/api/members?search={code}");
        using (var json = JsonDocument.Parse(basicBody))
        {
            var item = json.RootElement.GetProperty("items")[0];
            Assert.Equal(code, item.GetProperty("memberCode").GetString());
            Assert.Equal(3, item.EnumerateObject().Count()); // yalnızca id, memberCode, fullName
            Assert.False(item.TryGetProperty("phoneNumber", out _));
            Assert.False(item.TryGetProperty("nationalIdMasked", out _));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync("/api/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/members")).StatusCode);

        // Tek üye uç noktası aynı kuralları uygular.
        Guid id;
        using (var json = JsonDocument.Parse(fullBody))
        {
            id = json.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();
        }

        var oneFull = await all.GetStringAsync($"/api/members/{id}");
        Assert.Contains("nationalIdMasked", oneFull);
        Assert.DoesNotContain(tc, oneFull);
        var oneBasic = await basic.GetStringAsync($"/api/members/{id}");
        Assert.DoesNotContain("phoneNumber", oneBasic);
        Assert.DoesNotContain("nationalIdMasked", oneBasic);
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync($"/api/members/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await all.GetAsync($"/api/members/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task ListMembers_ValidatesPaging()
    {
        using var all = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsViewAll]));

        Assert.Equal(HttpStatusCode.BadRequest, (await all.GetAsync("/api/members?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await all.GetAsync("/api/members?pageSize=1000")).StatusCode);
    }

    [Fact]
    public async Task Me_ReturnsOwnMemberWithMaskedNationalId_ForImportedFarmerAccount()
    {
        using var importer = await ImporterAsync();
        var code = NewCode();
        var tc = FakeNationalId.Create();
        await ReportAsync(await PostAsync(importer, "/api/members/import", OneMember(code, tc, FakeNationalId.CreatePhone())));
        var userId = await WithDbAsync(db => db.Members.Where(m => m.MemberCode == code).Select(m => m.UserId).SingleAsync());

        // İçe aktarılan kullanıcı Farmer rolüyle gelir; Farmer'ın varsayılan izni Members.Records.View.Own'dur.
        using var farmer = fixture.CreateClient(userId);
        var response = await farmer.GetAsync("/api/members/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(code, body);
        Assert.Contains(tc[..3] + "******" + tc[9..], body);
        Assert.DoesNotContain(tc, body);

        // Üye kaydı olmayan kullanıcı (izni olsa bile) 404; izni olmayan 403.
        using var noMember = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsViewOwn]));
        Assert.Equal(HttpStatusCode.NotFound, (await noMember.GetAsync("/api/members/me")).StatusCode);
        using var noPermission = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewAll]));
        Assert.Equal(HttpStatusCode.Forbidden, (await noPermission.GetAsync("/api/members/me")).StatusCode);
    }
}
