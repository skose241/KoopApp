using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Milk.Entry;
using KoopApp.Api.Features.Milk.Records;
using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class MilkEditTests(DatabaseFixture fixture) : MilkTestBase(fixture)
{
    private static Task<HttpResponseMessage> CorrectAsync(HttpClient c, Guid id, decimal kg, string reason = "Tartı hatası", string? note = null)
        => c.PutAsJsonAsync($"/api/milk/records/{id}", new CorrectMilkRecordRequest(kg, reason, note), Web);

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient c, Guid id, string reason = "Yanlış üyeye girildi")
        => c.PostAsJsonAsync($"/api/milk/records/{id}/delete", new DeleteMilkRecordRequest(reason), Web);

    private async Task<(Person Employee, MemberInfo Member, Guid RecordId)> EmployeeWithRecordAsync(decimal kg = 40m)
    {
        var employee = await CreatePersonAsync([Roles.Employee]);
        var member = await NewMemberAsync();
        var result = await PostBatchAsync(ClientOf(employee), Entry(member.MemberId, Today, MilkShift.Morning, kg));
        return (employee, member, result.Results[0].RecordId!.Value);
    }

    // ---------- Düzeltme ----------

    [Fact]
    public async Task Employee_CorrectsOwnRecord_OnTheSameDay_AndTheAuditCarriesOldNewAndReason()
    {
        var (employee, member, recordId) = await EmployeeWithRecordAsync(40m);

        var response = await CorrectAsync(ClientOf(employee), recordId, 44.5m, "Tartı hatası");

        var dto = await ReadAsync<MilkRecordDto>(response);
        Assert.Equal(44.5m, dto.QuantityKg);
        Assert.NotNull(dto.UpdatedAtUtc);
        Assert.Equal(member.Code, dto.MemberCode);

        var logs = await WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.EntityId == recordId.ToString()).OrderBy(a => a.OccurredAtUtc).ToListAsync());
        var updated = Assert.Single(logs, l => l.Action == AuditActions.Updated);
        Assert.Contains("40", updated.OldValues);
        Assert.Contains("44.5", updated.NewValues);
        Assert.Equal(employee.UserId, updated.ActorUserId);
        Assert.Equal(AuditCategory.Financial, updated.Category);

        var corrected = Assert.Single(logs, l => l.Action == AuditActions.MilkRecordCorrected);
        using var json = JsonDocument.Parse(corrected.NewValues!);
        Assert.Equal(40m, json.RootElement.GetProperty("OldQuantityKg").GetDecimal());
        Assert.Equal(44.5m, json.RootElement.GetProperty("NewQuantityKg").GetDecimal());
        Assert.Equal("Tartı hatası", json.RootElement.GetProperty("Reason").GetString());
        Assert.Equal(employee.UserId, corrected.ActorUserId);
    }

    [Fact]
    public async Task Employee_CannotCorrectSomeoneElsesRecord_EvenOnTheSameDay()
    {
        var (_, _, recordId) = await EmployeeWithRecordAsync();
        var other = await ClientAsync(Roles.Employee);

        var response = await CorrectAsync(other, recordId, 1m);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("milk_edit_not_owner", (await ProblemOf(response)).Code);
    }

    [Fact]
    public async Task Employee_CannotCorrectOwnRecord_OnceTheDayThatItWasEnteredHasPassed()
    {
        var employee = await CreatePersonAsync([Roles.Employee]);
        var member = await NewMemberAsync();
        var recordId = await InsertRecordAsync(member.MemberId, Today.AddDays(-1), MilkShift.Evening, 10m, enteredBy: employee.UserId,
            createdAtUtc: DateTime.UtcNow.AddDays(-2)); // dün değil, önceki gün girilmiş

        var correct = await CorrectAsync(ClientOf(employee), recordId, 12m);
        var delete = await DeleteAsync(ClientOf(employee), recordId);

        Assert.Equal(HttpStatusCode.Forbidden, correct.StatusCode);
        Assert.Equal("milk_edit_day_passed", (await ProblemOf(correct)).Code);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal(10m, await WithDbAsync(db => db.MilkRecords.Where(r => r.Id == recordId).Select(r => r.QuantityKg).SingleAsync()));
    }

    [Fact]
    public async Task Employee_CanCorrectYesterdaysRecord_IfItWasEnteredToday()
    {
        // Kural "girildiği gün": dünün akşam vardiyası bugün girildiyse bugün düzeltilebilir.
        var employee = await CreatePersonAsync([Roles.Employee]);
        var member = await NewMemberAsync();
        var batch = await PostBatchAsync(ClientOf(employee), Entry(member.MemberId, Today.AddDays(-1), MilkShift.Evening, 9m));

        var response = await CorrectAsync(ClientOf(employee), batch.Results[0].RecordId!.Value, 10m);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Accounting_CorrectsAnyRecord_IncludingOldAndExcelOnes()
    {
        var member = await NewMemberAsync();
        var recordId = await InsertRecordAsync(member.MemberId, Today.AddMonths(-3), MilkShift.Morning, 10m, enteredBy: null,
            createdAtUtc: DateTime.UtcNow.AddMonths(-3), source: MilkSource.Excel);
        var accounting = await CreatePersonAsync([Roles.Accounting]);

        var response = await CorrectAsync(ClientOf(accounting), recordId, 11.25m, "Defter ile karşılaştırıldı", "not");

        var dto = await ReadAsync<MilkRecordDto>(response);
        Assert.Equal(11.25m, dto.QuantityKg);
        Assert.Equal("not", dto.Note);
        Assert.Equal(accounting.UserId, (await WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .FirstAsync(a => a.EntityId == recordId.ToString() && a.Action == AuditActions.MilkRecordCorrected))).ActorUserId);
    }

    [Fact]
    public async Task Correct_ReasonIsMandatory_AndQuantityRulesApply()
    {
        var (employee, _, recordId) = await EmployeeWithRecordAsync();
        var client = ClientOf(employee);

        Assert.Equal(HttpStatusCode.BadRequest, (await CorrectAsync(client, recordId, 5m, reason: "")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CorrectAsync(client, recordId, 5m, reason: "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CorrectAsync(client, recordId, 0m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CorrectAsync(client, recordId, 2000.5m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CorrectAsync(client, recordId, 1.234m)).StatusCode);
        Assert.Equal(40m, await WithDbAsync(db => db.MilkRecords.Where(r => r.Id == recordId).Select(r => r.QuantityKg).SingleAsync()));
    }

    [Fact]
    public async Task Correct_WithoutAnyChange_WritesNoAuditEvent()
    {
        var (employee, _, recordId) = await EmployeeWithRecordAsync(40m);

        Assert.Equal(HttpStatusCode.OK, (await CorrectAsync(ClientOf(employee), recordId, 40m)).StatusCode);

        Assert.False(await WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.EntityId == recordId.ToString() && a.Action == AuditActions.MilkRecordCorrected)));
    }

    [Fact]
    public async Task Correct_UnknownRecord_Is404_WithMilkRecordNotFoundCode()
    {
        var response = await CorrectAsync(await ClientAsync(Roles.Accounting), Guid.NewGuid(), 5m);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("milk_record_not_found", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AdminFarmerBoardCashier_CannotCorrectOrDelete()
    {
        var (_, _, recordId) = await EmployeeWithRecordAsync();

        foreach (var role in new[] { Roles.Admin, Roles.Farmer, Roles.Board, Roles.Cashier })
        {
            var client = await ClientAsync(role);
            Assert.Equal(HttpStatusCode.Forbidden, (await CorrectAsync(client, recordId, 1m)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(client, recordId)).StatusCode);
        }

        Assert.Equal(40m, await WithDbAsync(db => db.MilkRecords.Where(r => r.Id == recordId).Select(r => r.QuantityKg).SingleAsync()));
    }

    // ---------- Silme ----------

    [Fact]
    public async Task Employee_DeletesOwnRecord_SameDay_SoftDelete_KeepsHistory_AndTheSlotIsFreeAgain()
    {
        var (employee, member, recordId) = await EmployeeWithRecordAsync(40m);
        var client = ClientOf(employee);

        var response = await DeleteAsync(client, recordId, "Yanlış üyeye girildi");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        // Yumuşak silme: satır duruyor, silme bilgisi dolu; listede ve sayımlarda yok.
        var stored = await WithDbAsync(db => db.MilkRecords.AsNoTracking().SingleAsync(r => r.Id == recordId));
        Assert.NotNull(stored.DeletedAtUtc);
        Assert.Equal(employee.UserId, stored.DeletedByUserId);
        Assert.Equal("Yanlış üyeye girildi", stored.DeleteReason);
        var list = await ReadAsync<MilkRecordPage>(await (await ClientAsync(Roles.Accounting)).GetAsync(
            $"/api/milk/records?from={IsoDate(Today)}&to={IsoDate(Today)}&memberId={member.MemberId}"));
        Assert.Empty(list.Items);

        // Audit: eski değer + gerekçe.
        var deleted = await WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.EntityId == recordId.ToString() && a.Action == AuditActions.MilkRecordDeleted));
        using var json = JsonDocument.Parse(deleted.NewValues!);
        Assert.Equal(40m, json.RootElement.GetProperty("OldQuantityKg").GetDecimal());
        Assert.Equal("Yanlış üyeye girildi", json.RootElement.GetProperty("Reason").GetString());
        Assert.Equal(employee.UserId, deleted.ActorUserId);

        // Aynı üye/gün/vardiya için doğrusu girilebilir; eski kayıt sessizce dirilmez, aynı istemci kimliği de yeniden yazmaz.
        var again = await PostBatchAsync(client, Entry(member.MemberId, Today, MilkShift.Morning, 41m));
        Assert.Equal(MilkEntryStatus.Saved, again.Results[0].Status);
        Assert.Equal(2, await CountRecordsAsync(member.MemberId)); // biri silinmiş, biri yeni

        var replayOfDeleted = await PostBatchAsync(client, new MilkEntryInput(stored.ClientRecordId, member.MemberId, Today, MilkShift.Morning, 40m));
        Assert.Equal(MilkEntryStatus.AlreadySaved, replayOfDeleted.Results[0].Status);
        Assert.Equal(2, await CountRecordsAsync(member.MemberId));
    }

    [Fact]
    public async Task Delete_ReasonMandatory_And_SecondDeleteIs404()
    {
        var (employee, _, recordId) = await EmployeeWithRecordAsync();
        var client = ClientOf(employee);

        Assert.Equal(HttpStatusCode.BadRequest, (await DeleteAsync(client, recordId, "")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, recordId, "Yanlış kayıt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(client, recordId, "Yanlış kayıt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CorrectAsync(client, recordId, 5m)).StatusCode);
    }

    [Fact]
    public async Task Accounting_DeletesOthersRecords_Anytime()
    {
        var member = await NewMemberAsync();
        var recordId = await InsertRecordAsync(member.MemberId, Today.AddDays(-40), MilkShift.Morning, 10m, createdAtUtc: DateTime.UtcNow.AddDays(-40));

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(await ClientAsync(Roles.Accounting), recordId)).StatusCode);
    }

    // ---------- Kilit tek noktası (Faz 3) ----------

    [Fact]
    public async Task LockedPeriod_BlocksCorrectionAndDeletion_ThroughTheSingleLockSeam()
    {
        // Faz 3 hakediş kilidi IMilkPeriodLock arkasında gelecek; burada sahte kilitle tek kontrol noktasının çalıştığını kanıtlıyoruz.
        var lockedMonth = new DateOnly(2025, 6, 1);
        var member = await NewMemberAsync();
        var recordId = await InsertRecordAsync(member.MemberId, lockedMonth.AddDays(9), MilkShift.Morning, 10m, createdAtUtc: DateTime.UtcNow.AddYears(-1));
        var accounting = await CreatePersonAsync([Roles.Accounting]);

        // Kilitli ayı simüle eden ayrı sunucu: IMilkPeriodLock'u değiştirir.
        var locked = Fixture.CreateClientWithServices(services =>
            services.AddScoped<IMilkPeriodLock>(_ => new FixedMonthLock(lockedMonth)), accounting.UserId);

        var correct = await CorrectAsync(locked, recordId, 11m);
        var delete = await DeleteAsync(locked, recordId);
        Assert.Equal(HttpStatusCode.Conflict, correct.StatusCode);
        Assert.Equal("period_locked", (await ProblemOf(correct)).Code);
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);

        var batch = await ReadAsync<SaveMilkBatchResult>(await locked.PostAsJsonAsync("/api/milk/records/batch",
            new SaveMilkBatchRequest([Entry((await NewMemberAsync()).MemberId, lockedMonth.AddDays(3), MilkShift.Morning, 5m)]), Web));
        Assert.Equal("period_locked", batch.Results[0].ErrorCode);
        Assert.Equal(10m, await WithDbAsync(db => db.MilkRecords.Where(r => r.Id == recordId).Select(r => r.QuantityKg).SingleAsync()));
    }

    private sealed class FixedMonthLock(DateOnly month) : IMilkPeriodLock
    {
        public Task<bool> IsLockedAsync(DateOnly date, CancellationToken cancellationToken)
            => Task.FromResult(date.Year == month.Year && date.Month == month.Month);
    }
}
