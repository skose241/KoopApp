using System.Net;
using System.Net.Http.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Milk.Entry;
using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class MilkEntryTests(DatabaseFixture fixture) : MilkTestBase(fixture)
{
    // ---------- Vardiya tablosu ----------

    [Fact]
    public async Task ShiftSheet_ListsActiveMembersOnly_WithExistingRecords_AndNoPersonalFields()
    {
        var employee = await CreatePersonAsync([Roles.Employee]);
        var active = await NewMemberAsync();
        var inactive = await NewMemberAsync(active: false);
        var recordId = await InsertRecordAsync(active.MemberId, Today, MilkShift.Morning, 42.5m, enteredBy: employee.UserId);

        var response = await ClientOf(employee).GetAsync($"/api/milk/shift-sheet?date={IsoDate(Today)}&shift=Morning");
        var raw = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sheet = System.Text.Json.JsonSerializer.Deserialize<ShiftSheetDto>(raw, Web)!;

        var row = Assert.Single(sheet.Rows, r => r.MemberId == active.MemberId);
        Assert.Equal(active.Code, row.MemberCode);
        Assert.Equal(42.5m, row.Record!.QuantityKg);
        Assert.Equal(recordId, row.Record.Id);
        Assert.True(row.Record.CanEdit); // kendi girdiği ve bugün
        Assert.DoesNotContain(sheet.Rows, r => r.MemberId == inactive.MemberId);
        Assert.True(sheet.CanEnter);
        // TC/telefon alanı yanıtta hiç yok.
        Assert.DoesNotContain("phone", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nationalId", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ShiftSheet_FutureDate_Is400_AndOldDateIsReadOnlyForEmployee()
    {
        var employee = await ClientAsync(Roles.Employee);

        var future = await employee.GetAsync($"/api/milk/shift-sheet?date={IsoDate(Today.AddDays(1))}&shift=Morning");
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);

        var old = await ReadAsync<ShiftSheetDto>(await employee.GetAsync($"/api/milk/shift-sheet?date={IsoDate(Today.AddDays(-5))}&shift=Evening"));
        Assert.False(old.CanEnter);

        var accountingView = await ReadAsync<ShiftSheetDto>(
            await (await ClientAsync(Roles.Accounting)).GetAsync($"/api/milk/shift-sheet?date={IsoDate(Today.AddDays(-5))}&shift=Evening"));
        Assert.True(accountingView.CanEnter);
    }

    // ---------- Toplu kayıt: satır bazlı sonuç ----------

    [Fact]
    public async Task Batch_SavesValidRows_RejectsTheRestWithReasons_AndOneBadRowDoesNotBlockTheOthers()
    {
        var person = await CreatePersonAsync([Roles.Employee]);
        var client = ClientOf(person);
        var (m1, m2, m3, m4, m5, m6, m7, inactive) =
            (await NewMemberAsync(), await NewMemberAsync(), await NewMemberAsync(), await NewMemberAsync(), await NewMemberAsync(),
             await NewMemberAsync(), await NewMemberAsync(), await NewMemberAsync(active: false));
        var yesterday = Today.AddDays(-1);

        var result = await PostBatchAsync(client,
            Entry(m1.MemberId, Today, MilkShift.Morning, 54.10m),            // 0 geçerli
            Entry(m2.MemberId, yesterday, MilkShift.Evening, 12m),           // 1 geçerli (dün)
            Entry(m3.MemberId, Today, MilkShift.Morning, 0m),                // 2 sıfır
            Entry(m4.MemberId, Today, MilkShift.Morning, 2000.01m),          // 3 sınır aşımı
            Entry(m5.MemberId, Today, MilkShift.Morning, 10.123m),           // 4 3 ondalık
            Entry(m6.MemberId, Today.AddDays(1), MilkShift.Morning, 5m),     // 5 gelecek
            Entry(m7.MemberId, Today.AddDays(-2), MilkShift.Morning, 5m),    // 6 çok eski
            Entry(Guid.NewGuid(), Today, MilkShift.Morning, 5m),             // 7 bilinmeyen üye
            Entry(inactive.MemberId, Today, MilkShift.Morning, 5m),          // 8 pasif üye
            Entry(m1.MemberId, Today, MilkShift.Evening, 2000m, note: "sınırda"));  // 9 sınırdaki geçerli değer

        Assert.Equal(10, result.Results.Count);
        Assert.Equal(new SaveMilkBatchSummary(10, 3, 0, 7), result.Summary);
        Assert.Equal(MilkEntryStatus.Saved, result.Results[0].Status);
        Assert.Equal(54.10m, result.Results[0].QuantityKg);
        Assert.Equal(MilkEntryStatus.Saved, result.Results[1].Status);
        Assert.Equal("quantity_invalid", result.Results[2].ErrorCode);
        Assert.Equal("quantity_too_large", result.Results[3].ErrorCode);
        Assert.Equal("quantity_invalid", result.Results[4].ErrorCode);
        Assert.Equal("date_in_future", result.Results[5].ErrorCode);
        Assert.Equal("date_too_old", result.Results[6].ErrorCode);
        Assert.Equal("member_not_found", result.Results[7].ErrorCode);
        Assert.Equal("member_inactive", result.Results[8].ErrorCode);
        Assert.Equal(MilkEntryStatus.Saved, result.Results[9].Status);
        Assert.All(result.Results.Where(r => r.Status == MilkEntryStatus.Rejected), r => Assert.False(string.IsNullOrWhiteSpace(r.Message)));

        Assert.Equal(2, await CountRecordsAsync(m1.MemberId));
        Assert.Equal(1, await CountRecordsAsync(m2.MemberId));
        Assert.Equal(0, await CountRecordsAsync(m3.MemberId));
        Assert.Equal(0, await CountRecordsAsync(m6.MemberId));

        // Kayıt: kaynak, giren kullanıcı, Türkiye tarihi.
        var stored = await WithDbAsync(db => db.MilkRecords.AsNoTracking().SingleAsync(r => r.Id == result.Results[0].RecordId));
        Assert.Equal(MilkSource.Employee, stored.Source);
        Assert.Equal(person.UserId, stored.EnteredByUserId);
        Assert.Equal(Today, stored.Date);
    }

    [Fact]
    public async Task Batch_WritesAuditCreated_AsFinancial_WithTheActor()
    {
        var person = await CreatePersonAsync([Roles.Employee]);
        var member = await NewMemberAsync();

        var result = await PostBatchAsync(ClientOf(person), Entry(member.MemberId, Today, MilkShift.Morning, 33m));

        var log = await WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityType == nameof(MilkRecord) && a.EntityId == result.Results[0].RecordId.ToString()));
        Assert.Equal(AuditActions.Created, log.Action);
        Assert.Equal(AuditCategory.Financial, log.Category);
        Assert.Equal(person.UserId, log.ActorUserId);
        Assert.Contains("33", log.NewValues);
    }

    [Fact]
    public async Task Batch_SameClientId_IsIdempotent_FirstResultComesBack_NothingIsWrittenTwice()
    {
        var client = await ClientAsync(Roles.Employee);
        var member = await NewMemberAsync();
        var entry = Entry(member.MemberId, Today, MilkShift.Morning, 20m);

        var first = await PostBatchAsync(client, entry);
        var second = await PostBatchAsync(client, entry);

        Assert.Equal(MilkEntryStatus.Saved, first.Results[0].Status);
        Assert.Equal(MilkEntryStatus.AlreadySaved, second.Results[0].Status);
        Assert.Equal(first.Results[0].RecordId, second.Results[0].RecordId);
        Assert.Equal(20m, second.Results[0].QuantityKg);
        Assert.Equal(1, await CountRecordsAsync(member.MemberId));
        Assert.Equal(1, await WithDbAsync(db => db.AuditLogs.CountAsync(a => a.EntityType == nameof(MilkRecord) && a.EntityId == first.Results[0].RecordId.ToString())));
    }

    [Fact]
    public async Task Batch_SameClientIdTwiceInOneRequest_IsWrittenOnce()
    {
        var client = await ClientAsync(Roles.Employee);
        var member = await NewMemberAsync();
        var entry = Entry(member.MemberId, Today, MilkShift.Evening, 8m);

        var result = await PostBatchAsync(client, entry, entry);

        Assert.Equal([MilkEntryStatus.Saved, MilkEntryStatus.AlreadySaved], result.Results.Select(r => r.Status));
        Assert.Equal(1, await CountRecordsAsync(member.MemberId));
    }

    [Fact]
    public async Task Batch_SameClientId_WithDifferentContent_IsAConflict_NotSilentlyIgnored()
    {
        var client = await ClientAsync(Roles.Employee);
        var member = await NewMemberAsync();
        var id = Guid.NewGuid();
        await PostBatchAsync(client, Entry(member.MemberId, Today, MilkShift.Morning, 20m, clientId: id));

        var result = await PostBatchAsync(client, Entry(member.MemberId, Today, MilkShift.Morning, 25m, clientId: id));

        Assert.Equal(MilkEntryStatus.Rejected, result.Results[0].Status);
        Assert.Equal("client_id_conflict", result.Results[0].ErrorCode);
    }

    [Fact]
    public async Task Batch_SecondEntryForTheSameMemberDateShift_IsRejected_ExistingRecordIsKept()
    {
        var client = await ClientAsync(Roles.Employee);
        var member = await NewMemberAsync();
        await InsertRecordAsync(member.MemberId, Today, MilkShift.Morning, 30m);

        var result = await PostBatchAsync(client,
            Entry(member.MemberId, Today, MilkShift.Morning, 99m),
            Entry(member.MemberId, Today, MilkShift.Evening, 10m),
            Entry(member.MemberId, Today, MilkShift.Evening, 11m)); // aynı istekte aynı anahtar

        Assert.Equal("record_exists", result.Results[0].ErrorCode);
        Assert.Contains("30", result.Results[0].Message);
        Assert.Equal(MilkEntryStatus.Saved, result.Results[1].Status);
        Assert.Equal("duplicate_in_request", result.Results[2].ErrorCode);
        Assert.Equal(30m, await WithDbAsync(db => db.MilkRecords.Where(r => r.MemberId == member.MemberId && r.Shift == MilkShift.Morning).Select(r => r.QuantityKg).SingleAsync()));
    }

    [Fact]
    public async Task Batch_TwoParallelRequestsForTheSameKey_ExactlyOneRecordSurvives()
    {
        var client = await ClientAsync(Roles.Employee);
        var member = await NewMemberAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            PostBatchAsync(client, Entry(member.MemberId, Today, MilkShift.Morning, 15m))));

        Assert.Equal(1, results.Count(r => r.Results[0].Status == MilkEntryStatus.Saved));
        Assert.All(results.Where(r => r.Results[0].Status != MilkEntryStatus.Saved), r =>
        {
            Assert.Equal(MilkEntryStatus.Rejected, r.Results[0].Status);
            Assert.Equal("record_exists", r.Results[0].ErrorCode);
        });
        Assert.Equal(1, await CountRecordsAsync(member.MemberId));
    }

    // ---------- Tarih kuralı ----------

    [Fact]
    public async Task Dates_EmployeeTodayAndYesterday_AccountingAnyPastDate_NobodyTheFuture()
    {
        var employee = await ClientAsync(Roles.Employee);
        var accounting = await ClientAsync(Roles.Accounting);
        var member = await NewMemberAsync();
        var old = Today.AddYears(-1);

        var employeeResult = await PostBatchAsync(employee,
            Entry(member.MemberId, Today.AddDays(-1), MilkShift.Evening, 5m),
            Entry(member.MemberId, Today.AddDays(-2), MilkShift.Evening, 5m));
        Assert.Equal(MilkEntryStatus.Saved, employeeResult.Results[0].Status);
        Assert.Equal("date_too_old", employeeResult.Results[1].ErrorCode);

        var accountingResult = await PostBatchAsync(accounting,
            Entry(member.MemberId, old, MilkShift.Morning, 7m),
            Entry(member.MemberId, Today.AddDays(1), MilkShift.Morning, 7m));
        Assert.Equal(MilkEntryStatus.Saved, accountingResult.Results[0].Status);
        Assert.Equal("date_in_future", accountingResult.Results[1].ErrorCode);
    }

    // ---------- İstek doğrulaması ve yetki ----------

    [Fact]
    public async Task Batch_EmptyOrOversizedRequest_Is400()
    {
        var client = await ClientAsync(Roles.Employee);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/milk/records/batch", new SaveMilkBatchRequest([]), Web)).StatusCode);

        var tooMany = Enumerable.Range(0, SaveMilkBatchValidator.MaxEntries + 1)
            .Select(_ => Entry(Guid.NewGuid(), Today, MilkShift.Morning, 1m)).ToList();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/milk/records/batch", new SaveMilkBatchRequest(tooMany), Web)).StatusCode);

        var noClientId = new SaveMilkBatchRequest([new MilkEntryInput(Guid.Empty, Guid.NewGuid(), Today, MilkShift.Morning, 1m)]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/milk/records/batch", noClientId, Web)).StatusCode);

        // Boş (null) satır 500 değil 400 olmalı.
        using var nullEntry = new StringContent("{\"entries\":[null]}", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/milk/records/batch", nullEntry)).StatusCode);
    }

    [Fact]
    public async Task Batch_AdminFarmerBoardCashierAndAnonymous_CannotEnterMilk()
    {
        var member = await NewMemberAsync();
        var body = new SaveMilkBatchRequest([Entry(member.MemberId, Today, MilkShift.Morning, 5m)]);

        foreach (var role in new[] { Roles.Admin, Roles.Farmer, Roles.Board, Roles.Cashier })
        {
            var response = await (await ClientAsync(role)).PostAsJsonAsync("/api/milk/records/batch", body, Web);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Fixture.CreateClient().PostAsJsonAsync("/api/milk/records/batch", body, Web)).StatusCode);
        Assert.Equal(0, await CountRecordsAsync(member.MemberId));
    }

    [Fact]
    public async Task Batch_UserWithOnlyEditAny_CanEnter_UserWithOnlyViewCannot()
    {
        // Yetki roldan değil izinden gelir: Edit.Any tek başına giriş yetkisi verir (Muhasebe'nin geçmiş tarihli ekleme yolu).
        var member = await NewMemberAsync();
        var onlyEditAny = Fixture.CreateClient(await Fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsEditAny]));
        var onlyView = Fixture.CreateClient(await Fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewAll]));
        var body = new SaveMilkBatchRequest([Entry(member.MemberId, Today.AddDays(-30), MilkShift.Morning, 5m)]);

        var allowed = await ReadAsync<SaveMilkBatchResult>(await onlyEditAny.PostAsJsonAsync("/api/milk/records/batch", body, Web));
        Assert.Equal(MilkEntryStatus.Saved, allowed.Results[0].Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await onlyView.PostAsJsonAsync("/api/milk/records/batch", body, Web)).StatusCode);
    }
}
