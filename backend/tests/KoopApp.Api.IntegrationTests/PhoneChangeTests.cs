using System.Net;
using System.Net.Http.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Features.Users.PhoneChange;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Sms;
using KoopApp.Api.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Telefon değişikliği (belge, ilke 10): yeni telefona OTP, eski telefona bildirim, 72 saat PIN-sıfırlama beklemesi.</summary>
[Collection(DatabaseCollection.Name)]
public class PhoneChangeTests(DatabaseFixture fixture) : UserManagementTestBase(fixture)
{
    private static Task<HttpResponseMessage> StartAsync(HttpClient c, Guid userId, string newPhoneLocal)
        => c.PostAsJsonAsync($"/api/users/{userId}/phone-change/start", new { newPhoneNumber = newPhoneLocal });

    private static Task<HttpResponseMessage> VerifyAsync(HttpClient c, Guid userId, string newPhoneLocal, string code)
        => c.PostAsJsonAsync($"/api/users/{userId}/phone-change/verify", new { newPhoneNumber = newPhoneLocal, code });

    private static string E164(string local) => "+90" + local[1..];

    private static Task<HttpResponseMessage> ResetStartAsync(HttpClient c, string nationalId, string phoneLocal)
        => c.PostAsJsonAsync("/api/auth/password-reset/start", new { nationalId, phoneNumber = phoneLocal });

    private Task<ApplicationUser> UserAsync(Guid id) => WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));

    [Fact]
    public async Task ActiveAccount_NewPhoneGetsCode_OldPhoneGetsNotice_AndHoldStartsFor72Hours()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        var employee = await CreatePersonAsync([Roles.Employee]);
        await SignedInAsync(client, employee);
        var target = await CreatePersonAsync([Roles.Farmer], member: true);
        var newPhone = FakeNationalId.CreatePhone();

        var start = await StartAsync(client, target.UserId, newPhone);

        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var started = (await start.Content.ReadFromJsonAsync<PhoneChangeStarted>(Web))!;
        Assert.True(started.AccountActivated);
        Assert.Equal(72, started.PasswordResetHoldHours);
        // Kod YENİ telefona gitti; henüz hiçbir şey değişmedi.
        Assert.Single(Fixture.Sms.MessagesTo(E164(newPhone)));
        Assert.Equal(target.PhoneE164, (await UserAsync(target.UserId)).PhoneNumber);
        Assert.DoesNotContain(Fixture.Sms.MessagesTo(target.PhoneE164), m => m == SmsTexts.PhoneChangedNotice);

        // Yanlış kod değiştirmez.
        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(client, target.UserId, newPhone, "000000" == Fixture.Sms.LastCodeTo(E164(newPhone)) ? "111111" : "000000")).StatusCode);
        Assert.Equal(target.PhoneE164, (await UserAsync(target.UserId)).PhoneNumber);

        var verify = await VerifyAsync(client, target.UserId, newPhone, Fixture.Sms.LastCodeTo(E164(newPhone)));

        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        var done = (await verify.Content.ReadFromJsonAsync<PhoneChangeCompleted>(Web))!;
        Assert.True(done.OldPhoneNotified);
        var user = await UserAsync(target.UserId);
        Assert.Equal(E164(newPhone), user.PhoneNumber);
        Assert.Equal(E164(newPhone), await WithDbAsync(db => db.Members.Where(m => m.UserId == target.UserId).Select(m => m.PhoneNumber).SingleAsync()));
        Assert.InRange((user.PasswordResetBlockedUntilUtc!.Value - clock.GetUtcNow().UtcDateTime.AddHours(72)).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
        Assert.InRange((user.PasswordResetBlockedUntilUtc!.Value - done.PasswordResetHoldUntilUtc!.Value).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1)); // DB mikrosaniyeye yuvarlar
        // ESKİ telefona bilgilendirme gitti.
        Assert.Contains(SmsTexts.PhoneChangedNotice, Fixture.Sms.MessagesTo(target.PhoneE164));
        Assert.Contains("siz yapmadıysanız", SmsTexts.PhoneChangedNotice);
    }

    [Fact]
    public async Task DuringTheHold_PasswordResetReturnsTheSameAnswerAsAnUnknownAccount_SendsNoSms_AndPinKeepsWorking()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        var employee = await CreatePersonAsync([Roles.Employee]);
        await SignedInAsync(client, employee);
        var target = await CreatePersonAsync([Roles.Farmer], member: true);
        var newPhone = FakeNationalId.CreatePhone();
        await StartAsync(client, target.UserId, newPhone);
        Assert.Equal(HttpStatusCode.OK, (await VerifyAsync(client, target.UserId, newPhone, Fixture.Sms.LastCodeTo(E164(newPhone)))).StatusCode);

        using var anonymous = Fixture.CreateClientWith(clock);
        var smsBefore = Fixture.Sms.MessagesTo(E164(newPhone)).Count;

        var held = await ResetStartAsync(anonymous, target.NationalId, newPhone);
        var unknown = await ResetStartAsync(anonymous, FakeNationalId.Create(), FakeNationalId.CreatePhone());

        // Numaralandırma koruması: aynı 202 ve AYNI gövde.
        Assert.Equal(HttpStatusCode.Accepted, held.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await held.Content.ReadAsStringAsync());
        // SMS sessizce GİTMEZ (kota davranışıyla tutarlı: yanıt aynı, satır "gönderilmiş" sayılmaz).
        Assert.Equal(smsBefore, Fixture.Sms.MessagesTo(E164(newPhone)).Count);
        Assert.DoesNotContain(Fixture.Sms.MessagesTo(target.PhoneE164), m => m.Contains("doğrulama kodunuz"));
        // Bekleme nedeniyle satır "gönderilmiş" sayılmaz (UserId boş), yani telefon kotasını da tüketmez.
        var heldRows = await WithDbAsync(db => db.OtpChallenges.AsNoTracking().Where(c => c.Purpose == OtpPurpose.PasswordReset && c.UserId == null).CountAsync());
        Assert.True(heldRows >= 2);

        // Mevcut PIN çalışmaya devam eder.
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(anonymous, target)).StatusCode);

        // 72 saat dolunca "PIN'imi unuttum" yeniden çalışır.
        clock.Advance(TimeSpan.FromHours(72) + TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.Accepted, (await ResetStartAsync(anonymous, target.NationalId, newPhone)).StatusCode);
        Assert.Equal(smsBefore + 1, Fixture.Sms.MessagesTo(E164(newPhone)).Count);
    }

    [Fact]
    public async Task OldPhoneCannotRequestPasswordReset_AfterTheChange()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        await SignedInAsync(client, await CreatePersonAsync([Roles.Accounting]));
        var target = await CreatePersonAsync([Roles.Farmer]);
        var newPhone = FakeNationalId.CreatePhone();
        await StartAsync(client, target.UserId, newPhone);
        await VerifyAsync(client, target.UserId, newPhone, Fixture.Sms.LastCodeTo(E164(newPhone)));
        var oldPhoneSmsCount = Fixture.Sms.MessagesTo(target.PhoneE164).Count;

        using var anonymous = Fixture.CreateClientWith(clock);
        clock.Advance(TimeSpan.FromHours(73));
        Assert.Equal(HttpStatusCode.Accepted, (await ResetStartAsync(anonymous, target.NationalId, target.PhoneLocal)).StatusCode);

        Assert.Equal(oldPhoneSmsCount, Fixture.Sms.MessagesTo(target.PhoneE164).Count); // eski numaraya kod gitmez
    }

    [Fact]
    public async Task PendingAccount_ChangeIsImmediate_WithoutHoldOrOldPhoneNotice_AndActivationUsesTheNewPhone()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        await SignedInAsync(client, await CreatePersonAsync([Roles.Employee]));
        var target = await CreatePersonAsync([Roles.Farmer], activated: false, member: true);
        var newPhone = FakeNationalId.CreatePhone();

        var start = await StartAsync(client, target.UserId, newPhone);
        var started = (await start.Content.ReadFromJsonAsync<PhoneChangeStarted>(Web))!;
        Assert.False(started.AccountActivated);
        Assert.Equal(0, started.PasswordResetHoldHours);
        // Aktive edilmemiş hesapta da yeni telefon doğrulaması yapılır.
        Assert.Equal(target.PhoneE164, (await UserAsync(target.UserId)).PhoneNumber);

        var verify = await VerifyAsync(client, target.UserId, newPhone, Fixture.Sms.LastCodeTo(E164(newPhone)));

        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        var done = (await verify.Content.ReadFromJsonAsync<PhoneChangeCompleted>(Web))!;
        Assert.False(done.OldPhoneNotified);
        Assert.Null(done.PasswordResetHoldUntilUtc);
        var user = await UserAsync(target.UserId);
        Assert.Equal(E164(newPhone), user.PhoneNumber);
        Assert.Null(user.PasswordResetBlockedUntilUtc);
        Assert.Empty(Fixture.Sms.MessagesTo(target.PhoneE164)); // eski telefona SMS yok

        // İlk giriş artık YENİ telefonla çalışır; eskisiyle kod gelmez.
        using var anonymous = Fixture.CreateClientWith(clock);
        await anonymous.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = target.NationalId, phoneNumber = target.PhoneLocal });
        Assert.Empty(Fixture.Sms.MessagesTo(target.PhoneE164));
        await anonymous.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = target.NationalId, phoneNumber = newPhone });
        Assert.Equal(2, Fixture.Sms.MessagesTo(E164(newPhone)).Count); // 1) değişiklik kodu 2) giriş kodu
    }

    [Fact]
    public async Task OutstandingLoginCodes_AreInvalidatedByThePhoneChange()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        await SignedInAsync(client, await CreatePersonAsync([Roles.Employee]));
        var target = await CreatePersonAsync([Roles.Farmer], activated: false);
        using var anonymous = Fixture.CreateClientWith(clock);
        await anonymous.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = target.NationalId, phoneNumber = target.PhoneLocal });
        var oldCode = Fixture.Sms.LastCodeTo(target.PhoneE164);
        var newPhone = FakeNationalId.CreatePhone();
        await StartAsync(client, target.UserId, newPhone);
        await VerifyAsync(client, target.UserId, newPhone, Fixture.Sms.LastCodeTo(E164(newPhone)));

        // Eski telefona gitmiş giriş kodu yeni telefonla bile doğrulanamaz.
        var verify = await anonymous.PostAsJsonAsync("/api/auth/activation/verify", new { nationalId = target.NationalId, phoneNumber = newPhone, code = oldCode });

        Assert.Equal(HttpStatusCode.BadRequest, verify.StatusCode);
    }

    [Fact]
    public async Task OtpLimits_Cooldown_LatestRequestWins_AndFiveWrongAttemptsBurnTheCode()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        await SignedInAsync(client, await CreatePersonAsync([Roles.Employee]));
        var target = await CreatePersonAsync([Roles.Farmer]);
        var newPhone = FakeNationalId.CreatePhone();

        await StartAsync(client, target.UserId, newPhone);
        var first = Fixture.Sms.LastCodeTo(E164(newPhone));
        var cooldown = await StartAsync(client, target.UserId, newPhone);
        Assert.Equal(HttpStatusCode.TooManyRequests, cooldown.StatusCode);
        Assert.NotNull(cooldown.Headers.RetryAfter);

        clock.Advance(TimeSpan.FromSeconds(61));
        await StartAsync(client, target.UserId, newPhone);
        var second = Fixture.Sms.LastCodeTo(E164(newPhone));
        if (first == second)
        {
            clock.Advance(TimeSpan.FromSeconds(61));
            await StartAsync(client, target.UserId, newPhone);
            second = Fixture.Sms.LastCodeTo(E164(newPhone));
        }

        // En son istek geçerli: eski kod artık çalışmaz (5 deneme hakkından 1'ini yakar).
        if (first != second)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(client, target.UserId, newPhone, first)).StatusCode);
        }

        // 5 yanlış denemeden sonra doğru kod bile geçmez.
        var wrong = second == "000000" ? "111111" : "000000";
        for (var i = 0; i < AuthPolicy.MaxOtpAttempts; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(client, target.UserId, newPhone, wrong)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(client, target.UserId, newPhone, second)).StatusCode);
        Assert.Equal(target.PhoneE164, (await UserAsync(target.UserId)).PhoneNumber);
    }

    [Fact]
    public async Task ExpiredCode_IsRejected()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        await SignedInAsync(client, await CreatePersonAsync([Roles.Employee]));
        var target = await CreatePersonAsync([Roles.Farmer]);
        var newPhone = FakeNationalId.CreatePhone();
        await StartAsync(client, target.UserId, newPhone);

        clock.Advance(AuthPolicy.OtpLifetime + TimeSpan.FromSeconds(1));
        // Oturum jetonu da süresi dolduğu için yenilenir.
        await SignedInAsync(client, await CreatePersonAsync([Roles.Employee]));

        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(client, target.UserId, newPhone, Fixture.Sms.LastCodeTo(E164(newPhone)))).StatusCode);
    }

    [Fact]
    public async Task PhoneBelongingToAnotherAccountOrMember_IsRejected_AndSamePhoneIsRejected()
    {
        using var client = ClientOf(await CreatePersonAsync([Roles.Employee]));
        var target = await CreatePersonAsync([Roles.Farmer]);
        var otherMember = await CreatePersonAsync([Roles.Farmer], member: true);
        var otherStaff = await CreatePersonAsync([Roles.Employee]);

        foreach (var taken in new[] { otherMember.PhoneLocal, otherStaff.PhoneLocal })
        {
            var response = await StartAsync(client, target.UserId, taken);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("phone_in_use", (await ProblemOf(response)).Code);
            Assert.DoesNotContain(Fixture.Sms.MessagesTo(E164(taken)), m => m.Contains("telefon değişikliği"));
        }

        var same = await StartAsync(client, target.UserId, target.PhoneLocal);
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        Assert.Equal("phone_unchanged", (await ProblemOf(same)).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await StartAsync(client, target.UserId, "12345")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await StartAsync(client, Guid.NewGuid(), FakeNationalId.CreatePhone())).StatusCode);
    }

    [Fact]
    public async Task OtpOfThePhoneChangePurpose_CannotBeUsedInTheLoginFlow()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        await SignedInAsync(client, await CreatePersonAsync([Roles.Employee]));
        var target = await CreatePersonAsync([Roles.Farmer]);
        var newPhone = FakeNationalId.CreatePhone();
        await StartAsync(client, target.UserId, newPhone);
        var code = Fixture.Sms.LastCodeTo(E164(newPhone));

        using var anonymous = Fixture.CreateClientWith(clock);
        foreach (var flow in new[] { "activation", "password-reset" })
        {
            var verify = await anonymous.PostAsJsonAsync($"/api/auth/{flow}/verify", new { nationalId = target.NationalId, phoneNumber = newPhone, code });
            Assert.Equal(HttpStatusCode.BadRequest, verify.StatusCode);
        }
    }

    [Fact]
    public async Task AdminAndBoard_CannotChangePhones_Employee_And_Accounting_Can()
    {
        var target = await CreatePersonAsync([Roles.Farmer]);

        foreach (var role in new[] { Roles.Admin, Roles.Board, Roles.Farmer, Roles.Cashier })
        {
            using var client = ClientOf(await CreatePersonAsync([role]));
            Assert.Equal(HttpStatusCode.Forbidden, (await StartAsync(client, target.UserId, FakeNationalId.CreatePhone())).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await VerifyAsync(client, target.UserId, FakeNationalId.CreatePhone(), "123456")).StatusCode);
        }

        foreach (var role in new[] { Roles.Employee, Roles.Accounting })
        {
            using var client = ClientOf(await CreatePersonAsync([role]));
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(client, target.UserId, FakeNationalId.CreatePhone())).StatusCode);
        }
    }

    [Fact]
    public async Task Audit_RecordsWhoStartedAndWhoseAccount_WithoutAnyPhoneNumber()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Fixture.CreateClientWith(clock);
        var employee = await CreatePersonAsync([Roles.Employee]);
        await SignedInAsync(client, employee);
        var target = await CreatePersonAsync([Roles.Farmer], member: true);
        var newPhone = FakeNationalId.CreatePhone();
        await StartAsync(client, target.UserId, newPhone);
        await VerifyAsync(client, target.UserId, newPhone, Fixture.Sms.LastCodeTo(E164(newPhone)));

        var started = Assert.Single(await AuditOfAsync(AuditActions.PhoneChangeStarted, target.UserId.ToString()));
        var changed = Assert.Single(await AuditOfAsync(AuditActions.PhoneChanged, target.UserId.ToString()));
        Assert.All(new[] { started, changed }, a =>
        {
            Assert.Equal(employee.UserId, a.ActorUserId); // kim yaptı
            Assert.Equal(target.UserId, a.OnBehalfOfUserId); // kimin adına
            Assert.Equal(AuditCategory.Technical, a.Category);
        });

        // Telefon alanı için yalnızca "değişti": ne eski ne yeni numara hiçbir audit kaydında geçer (KVKK).
        var userUpdates = await WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityId == target.UserId.ToString() || a.Action == AuditActions.PhoneChanged).ToListAsync());
        var allText = string.Join("\n", userUpdates.Select(a => (a.OldValues ?? "") + (a.NewValues ?? "")));
        Assert.DoesNotContain(target.PhoneLocal[1..], allText, StringComparison.Ordinal);
        Assert.DoesNotContain(newPhone[1..], allText, StringComparison.Ordinal);
        Assert.Contains("<değişti>", allText, StringComparison.Ordinal);
        var memberUpdate = await WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "Member" && a.Action == AuditActions.Updated && a.ActorUserId == employee.UserId).ToListAsync());
        Assert.DoesNotContain(memberUpdate, a => (a.NewValues ?? "").Contains(newPhone[1..]));
    }

    [Fact]
    public async Task Lookup_FindsMembersAndStaff_NarrowFieldsOnly_EmptySearchReturnsNothing()
    {
        var employee = await CreatePersonAsync([Roles.Employee]);
        var staff = await CreatePersonAsync([Roles.Cashier]); // üye olmayan personel
        var member = await CreatePersonAsync([Roles.Farmer], member: true);
        using var client = ClientOf(employee);

        foreach (var (person, isMember) in new[] { (staff, false), (member, true) })
        {
            var raw = await client.GetStringAsync($"/api/users/phone-change-lookup?search={person.NationalId}");
            var item = Assert.Single(System.Text.Json.JsonSerializer.Deserialize<List<KoopApp.Api.Features.Users.PhoneChangeLookup.PhoneChangeLookupItem>>(raw, Web)!);
            Assert.Equal(person.UserId, item.UserId);
            Assert.Equal(isMember, item.MemberCode is not null);
            Assert.True(item.AccountActivated);
            Assert.Matches(@"^\d{3}\*{6}\d{2}$", item.NationalIdMasked!);
            Assert.DoesNotContain(person.NationalId, raw, StringComparison.Ordinal);
            Assert.DoesNotContain(person.PhoneLocal[1..], raw, StringComparison.Ordinal);
            Assert.DoesNotContain("phone", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("role", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("proposal", raw, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("[]", await client.GetStringAsync("/api/users/phone-change-lookup"));
        Assert.Equal("[]", await client.GetStringAsync("/api/users/phone-change-lookup?search=%20%20"));
    }

    [Fact]
    public async Task Lookup_IsForbidden_ForAdminAndOthers_AndCapsResults()
    {
        foreach (var role in new[] { Roles.Admin, Roles.Board, Roles.Cashier, Roles.Farmer })
        {
            using var c = ClientOf(await CreatePersonAsync([role]));
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/users/phone-change-lookup?search=a")).StatusCode);
        }

        using var anonymous = Fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/users/phone-change-lookup?search=a")).StatusCode);

        using var accounting = ClientOf(await CreatePersonAsync([Roles.Accounting]));
        var list = await accounting.GetFromJsonAsync<List<KoopApp.Api.Features.Users.PhoneChangeLookup.PhoneChangeLookupItem>>("/api/users/phone-change-lookup?search=Test", Web);
        Assert.InRange(list!.Count, 1, 20);
    }
}
