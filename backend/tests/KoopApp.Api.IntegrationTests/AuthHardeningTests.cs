using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Api.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

/// <summary>Faz 1 inceleme düzeltmeleri: eşzamanlılık, numaralandırma, hizmet engelleme, içe aktarma güvenliği, KVKK maskeleme.</summary>
[Collection(DatabaseCollection.Name)]
public class AuthHardeningTests(DatabaseFixture fixture)
{
    private const string Pin = "739518";
    private const string OtherPin = "482916";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Random Rng = new();

    private sealed record Account(string Code, string NationalId, string PhoneLocal, string PhoneE164);

    private sealed record Session(string AccessToken, string RefreshToken);

    private sealed record SetupToken(string PasswordSetupToken);

    private sealed record Problem(int Status, string? Title, string? Detail, string? Code);

    private static Account NewAccount()
    {
        string code;
        lock (Rng)
        {
            code = new string(Enumerable.Range(0, 6).Select(_ => (char)('A' + Rng.Next(26))).ToArray()) + "-001";
        }

        var phone = FakeNationalId.CreatePhone();
        return new Account(code, FakeNationalId.Create(), phone, "+90" + phone[1..]);
    }

    private static MultipartFormDataContent Form(Account a, string name = "Deneme Kişi")
    {
        var workbook = new MemberWorkbookBuilder().AddMember(a.Code, a.NationalId, name, a.PhoneLocal, "Merkez", "0");
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(workbook.Build());
        file.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "uyeler.xlsx");
        form.Add(new StringContent("2026-11"), "openingBalancePeriod");
        return form;
    }

    private async Task<HttpClient> ImporterAsync()
        => fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsImport]));

    private async Task<Account> ImportAsync(string name = "Deneme Kişi")
    {
        var a = NewAccount();
        using var form = Form(a, name);
        var response = await (await ImporterAsync()).PostAsync("/api/members/import", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return a;
    }

    private async Task<Session> ActivateAsync(HttpClient client, Account a, string pin = Pin)
    {
        await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        var verify = await client.PostAsJsonAsync("/api/auth/activation/verify",
            new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal, code = fixture.Sms.LastCodeTo(a.PhoneE164) });
        var token = (await verify.Content.ReadFromJsonAsync<SetupToken>(Web))!;
        var set = await client.PostAsJsonAsync("/api/auth/password/set", new { passwordSetupToken = token.PasswordSetupToken, newPassword = pin });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        return (await set.Content.ReadFromJsonAsync<Session>(Web))!;
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, Account a, string pin)
        => client.PostAsJsonAsync("/api/auth/login", new { nationalId = a.NationalId, password = pin });

    private static async Task<Problem> ProblemOf(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        return new Problem((int)response.StatusCode,
            root.TryGetProperty("title", out var t) ? t.GetString() : null,
            root.TryGetProperty("detail", out var d) ? d.GetString() : null,
            root.TryGetProperty("code", out var c) ? c.GetString() : null);
    }

    private async Task<T> WithDbAsync<T>(Func<KoopAppDbContext, Task<T>> action)
    {
        await using var scope = fixture.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<KoopAppDbContext>());
    }

    private async Task<ApplicationUser> UserOfAsync(Account a)
    {
        await using var scope = fixture.CreateScope();
        var hash = scope.ServiceProvider.GetRequiredService<INationalIdProtector>().ComputeLookupHash(a.NationalId);
        return await scope.ServiceProvider.GetRequiredService<KoopAppDbContext>().Users.AsNoTracking().SingleAsync(u => u.NationalIdHash == hash);
    }

    private async Task<string> HashOf(Account a)
    {
        await using var scope = fixture.CreateScope();
        return scope.ServiceProvider.GetRequiredService<INationalIdProtector>().ComputeLookupHash(a.NationalId);
    }

    private async Task SqlAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        await cmd.ExecuteNonQueryAsync();
    }

    // ---- 1) atomik sayaçlar ----

    [Fact]
    public async Task ParallelWrongPins_AreAllCounted_NoServerErrors_AndAccountLocksExactlyOnce()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => LoginAsync(client, a, OtherPin)));

        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests));
        Assert.True(responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized) <= AuthPolicy.MaxFailedPasswordAttempts - 1 + 15,
            "kilit sonrası denemeler 429 almalı");

        var hash = await HashOf(a);
        var row = await WithDbAsync(db => db.LoginThrottles.AsNoTracking().SingleAsync(t => t.NationalIdHash == hash));
        Assert.Equal(AuthPolicy.MaxFailedPasswordAttempts + 1, row.FailedCount); // artışlar kaybolmadı; kilit sonrası denemeler sayacı eşiğin 1 üstünde (taşma işareti) tutar
        Assert.NotNull(row.LockedUntilUtc);

        var user = await UserOfAsync(a);
        Assert.Equal(0, user.ConsecutiveLockoutCount); // tek IP (çift kilidi) ardışık kilit sayacını tetikleyemez
        Assert.Equal(0, await WithDbAsync(db => db.AuditLogs.CountAsync(l => l.Action == AuditActions.AccountLocked && l.EntityId == user.Id.ToString())));
        var wide = await WithDbAsync(db => db.LoginNationalIdThrottles.AsNoTracking().SingleAsync(t => t.NationalIdHash == hash));
        Assert.Equal(AuthPolicy.MaxFailedPasswordAttempts, wide.FailedCount); // TC sayacı yalnızca çiftin saydığı denemeleri sayar (yarışan fazlalık şişirmez)
        Assert.Null(wide.LockedUntilUtc);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client, a, Pin)).StatusCode);
    }

    [Fact]
    public async Task ParallelWrongOtpAttempts_AreAllCounted_AndCodeBecomesInvalid()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();
        await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        var correct = fixture.Sms.LastCodeTo(a.PhoneE164);
        var wrong = correct == "000000" ? "111111" : "000000";

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            client.PostAsJsonAsync("/api/auth/activation/verify", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal, code = wrong })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode)); // 500 yok
        var userId = (await UserOfAsync(a)).Id;
        var challenge = await WithDbAsync(db => db.OtpChallenges.AsNoTracking().SingleAsync(c => c.UserId == userId));
        Assert.Equal(AuthPolicy.MaxOtpAttempts, challenge.FailedAttempts);
        Assert.NotNull(challenge.ConsumedAtUtc);

        var late = await client.PostAsJsonAsync("/api/auth/activation/verify", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal, code = correct });
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
    }

    [Fact]
    public async Task ParallelCorrectOtp_YieldsExactlyOneSetupToken()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();
        await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        var code = fixture.Sms.LastCodeTo(a.PhoneE164);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            client.PostAsJsonAsync("/api/auth/activation/verify", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal, code })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
    }

    // ---- Y1) kilit (TC, IP) çifti + TC başına geniş sınır ----

    private static Task<HttpResponseMessage> LoginFromAsync(HttpClient client, Account a, string pin, string ip)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { nationalId = a.NationalId, password = pin }),
        };
        request.Headers.Add(HeaderClientIpResolver.HeaderName, ip);
        return client.SendAsync(request);
    }

    [Fact]
    public async Task AttackFromAnotherIp_DoesNotLockTheRealUser()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);

        // Saldırgan başka bir IP'den 5 yanlış girer: kendi (TC, IP) çifti kilitlenir.
        for (var i = 0; i < AuthPolicy.MaxFailedPasswordAttempts - 1; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginFromAsync(client, a, OtherPin, "203.0.113.9")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginFromAsync(client, a, OtherPin, "203.0.113.9")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginFromAsync(client, a, Pin, "203.0.113.9")).StatusCode);

        // Gerçek kullanıcı kendi IP'sinden etkilenmeden girer.
        Assert.Equal(HttpStatusCode.OK, (await LoginFromAsync(client, a, Pin, "198.51.100.7")).StatusCode);
        Assert.Equal(AccountStatus.Active, (await UserOfAsync(a)).AccountStatus);
    }

    [Fact]
    public async Task AttackFromASingleIp_CannotInvalidateThePin_EvenOverManyHours()
    {
        var a = await ImportAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        await ActivateAsync(client, a);

        // 12 tur: her turda 5 yanlış (çift kilidi), kilit dolsun diye 16 dk ilerle (~3,2 saat; saatte en çok 20 yanlış sayılır).
        for (var round = 0; round < 12; round++)
        {
            for (var i = 0; i < AuthPolicy.MaxFailedPasswordAttempts; i++)
            {
                await LoginFromAsync(client, a, OtherPin, "203.0.113.9");
            }

            clock.Advance(AuthPolicy.LockoutDuration + TimeSpan.FromMinutes(1));
        }

        var user = await UserOfAsync(a);
        Assert.Equal(AccountStatus.Active, user.AccountStatus);
        Assert.Equal(0, user.ConsecutiveLockoutCount);
        Assert.False(await WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.PinInvalidated && l.EntityId == user.Id.ToString())));
        Assert.Equal(HttpStatusCode.OK, (await LoginFromAsync(client, a, Pin, "198.51.100.7")).StatusCode);
    }

    [Fact]
    public async Task AttackFromManyIps_IsStoppedByTheNationalIdLimit_AndLocksEveryone()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < AuthPolicy.MaxFailedPasswordAttemptsPerNationalId; i++)
        {
            statuses.Add((await LoginFromAsync(client, a, OtherPin, $"192.0.2.{i}")).StatusCode); // her yanlış ayrı IP: çift kilidi hiç tetiklenmez
        }

        Assert.All(statuses.Take(AuthPolicy.MaxFailedPasswordAttemptsPerNationalId - 1), s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
        // TC kilitli: gerçek kullanıcı dahil temiz bir IP'den doğru PIN bile geçmez (dağıtık saldırının bedeli).
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginFromAsync(client, a, Pin, "198.51.100.7")).StatusCode);
        Assert.Equal(1, (await UserOfAsync(a)).ConsecutiveLockoutCount);
    }

    [Fact]
    public async Task FrozenClock_ParallelFailuresFromManyIps_LockOnce_AndConsecutiveCounterGrowsByOne()
    {
        var a = await ImportAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow); // donmuş saat: tüm istekler AYNI zaman damgasını görür
        using var client = fixture.CreateClientWith(clock);
        await ActivateAsync(client, a);
        var attempts = AuthPolicy.MaxFailedPasswordAttemptsPerNationalId + 10;

        var responses = await Task.WhenAll(Enumerable.Range(0, attempts).Select(i => LoginFromAsync(client, a, OtherPin, $"192.0.2.{i}")));

        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        var user = await UserOfAsync(a);
        Assert.Equal(1, user.ConsecutiveLockoutCount);
        Assert.Equal(1, await WithDbAsync(db => db.AuditLogs.CountAsync(l => l.Action == AuditActions.AccountLocked && l.EntityId == user.Id.ToString())));
    }

    [Fact]
    public async Task FrozenClock_ParallelFailuresFromOneIp_PairLockDoesNotTouchConsecutiveCounter()
    {
        var a = await ImportAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        await ActivateAsync(client, a);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => LoginAsync(client, a, OtherPin)));

        var hash = await HashOf(a);
        var wide = await WithDbAsync(db => db.LoginNationalIdThrottles.AsNoTracking().SingleAsync(t => t.NationalIdHash == hash));
        Assert.Equal(AuthPolicy.MaxFailedPasswordAttempts, wide.FailedCount); // yalnızca çiftin saydığı denemeler
        Assert.Equal(0, (await UserOfAsync(a)).ConsecutiveLockoutCount);
    }

    [Fact]
    public async Task ParallelFailuresFromManyIps_AreAllCounted_AndTheNationalIdLocksExactlyOnce()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);
        var attempts = AuthPolicy.MaxFailedPasswordAttemptsPerNationalId + 10;

        var responses = await Task.WhenAll(Enumerable.Range(0, attempts).Select(i => LoginFromAsync(client, a, OtherPin, $"192.0.2.{i}")));

        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        var hash = await HashOf(a);
        var row = await WithDbAsync(db => db.LoginNationalIdThrottles.AsNoTracking().SingleAsync(t => t.NationalIdHash == hash));
        Assert.Equal(AuthPolicy.MaxFailedPasswordAttemptsPerNationalId + 1, row.FailedCount); // kayıp artış yok; kilit sonrası fazlalık eşiğin 1 üstünde sınırlı kalır
        Assert.NotNull(row.LockedUntilUtc);
        var user = await UserOfAsync(a);
        Assert.Equal(1, user.ConsecutiveLockoutCount);
        Assert.Equal(1, await WithDbAsync(db => db.AuditLogs.CountAsync(l => l.Action == AuditActions.AccountLocked && l.EntityId == user.Id.ToString())));
    }

    [Fact]
    public async Task ManyIpAttack_Responses_AreIdentical_ForRegisteredAndUnregisteredTc()
    {
        var registered = await ImportAsync();
        var unknown = NewAccount();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, registered);

        var traces = new List<List<Problem>>();
        foreach (var account in new[] { unknown, registered })
        {
            var trace = new List<Problem>();
            for (var i = 0; i < AuthPolicy.MaxFailedPasswordAttemptsPerNationalId + 2; i++)
            {
                trace.Add(await ProblemOf(await LoginFromAsync(client, account, OtherPin, $"192.0.2.{i}")));
            }

            traces.Add(trace);
        }

        Assert.Equal(traces[0], traces[1]);
        Assert.Equal((401, "invalid_credentials"), (traces[0][0].Status, traces[0][0].Code));
        Assert.Equal((429, "account_locked"), (traces[0][AuthPolicy.MaxFailedPasswordAttemptsPerNationalId - 1].Status, traces[0][AuthPolicy.MaxFailedPasswordAttemptsPerNationalId - 1].Code));
    }

    // ---- bulgu 4) telefon başına OTP kotası yalnızca gerçek SMS'leri sayar ----

    [Fact]
    public async Task UnmatchedRequests_ForTheSamePhone_DoNotConsumeThePhoneQuota()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();

        // Kurbanın telefonunu bilen biri rastgele TC'lerle istek atar (her biri ayrı (TC, telefon) çifti, hiçbiri eşleşmez).
        for (var i = 0; i < AuthPolicy.MaxOtpRequestsPerHour + 2; i++)
        {
            var r = await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = FakeNationalId.Create(), phoneNumber = a.PhoneLocal });
            Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        }

        var real = await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        Assert.Equal(HttpStatusCode.Accepted, real.StatusCode);
        Assert.Single(fixture.Sms.MessagesTo(a.PhoneE164)); // gerçek sahip kodunu aldı
    }

    [Fact]
    public async Task WhenPhoneQuotaIsFull_MatchedAndUnmatchedResponses_AreIdentical_AndNoSmsIsSent()
    {
        var a = await ImportAsync();
        var userId = (await UserOfAsync(a)).Id;
        string phoneHash;
        await using (var scope = fixture.CreateScope())
        {
            phoneHash = scope.ServiceProvider.GetRequiredService<IKeyedHasher>().Compute("phone", a.PhoneE164);
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            // Telefona bu saat içinde 5 SMS gitmiş (başka (TC, telefon) çiftlerinden; çift sınırı bu isteği yakalamaz).
            for (var i = 0; i < AuthPolicy.MaxOtpRequestsPerHour; i++)
            {
                db.OtpChallenges.Add(new OtpChallenge
                {
                    Purpose = OtpPurpose.Activation,
                    NationalIdHash = new string((char)('a' + i), 64),
                    PhoneHash = phoneHash,
                    UserId = userId,
                    CodeHash = "x",
                    CreatedAtUtc = DateTime.UtcNow,
                    ExpiresAtUtc = DateTime.UtcNow.AddMinutes(5),
                });
            }

            await db.SaveChangesAsync();
        }

        using var client = fixture.CreateClient();
        var matched = await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        var unmatched = await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = FakeNationalId.Create(), phoneNumber = a.PhoneLocal });

        Assert.Equal(HttpStatusCode.Accepted, matched.StatusCode);
        Assert.Equal(matched.StatusCode, unmatched.StatusCode);
        Assert.Equal(await unmatched.Content.ReadAsStringAsync(), await matched.Content.ReadAsStringAsync());
        Assert.Empty(fixture.Sms.MessagesTo(a.PhoneE164)); // kota dolu: SMS sessizce gönderilmez
    }

    // ---- 2) kullanıcı numaralandırma ----

    [Fact]
    public async Task LoginResponses_AreIdentical_ForUnknownActivePendingAndInactiveAccounts()
    {
        var active = await ImportAsync();
        var pending = await ImportAsync();
        var inactive = await ImportAsync();
        var unknown = NewAccount();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, active);
        await ActivateAsync(client, inactive);
        await SqlAsync("""update "Users" set "IsActive" = false where "Id" = @id""", ("id", (await UserOfAsync(inactive)).Id));

        // Her hesap türü için 6 ardışık yanlış deneme: (durum, title, detail, code) dizileri BİREBİR aynı olmalı;
        // 5. denemede hepsi 429 account_locked olur (kayıtlı TC'nin kilitlenmesi ayırt edici olmaz).
        var traces = new List<List<Problem>>();
        foreach (var account in new[] { unknown, active, pending, inactive })
        {
            var trace = new List<Problem>();
            for (var i = 0; i < 6; i++)
            {
                trace.Add(await ProblemOf(await LoginAsync(client, account, OtherPin)));
            }

            traces.Add(trace);
        }

        Assert.All(traces[0].Take(4), p => Assert.Equal((401, "invalid_credentials"), (p.Status, p.Code)));
        Assert.All(traces[0].Skip(4), p => Assert.Equal((429, "account_locked"), (p.Status, p.Code)));
        Assert.Contains("PIN'imi unuttum", traces[0][0].Detail);
        foreach (var trace in traces.Skip(1))
        {
            Assert.Equal(traces[0], trace);
        }
    }

    [Fact]
    public async Task AccountWithInvalidatedPin_GetsSame401_AsWrongPin()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);
        await SqlAsync("""update "Users" set "AccountStatus" = 'PasswordResetRequired', "PasswordHash" = null where "Id" = @id""", ("id", (await UserOfAsync(a)).Id));

        var invalidated = await ProblemOf(await LoginAsync(client, a, Pin));
        var unknown = await ProblemOf(await LoginAsync(client, NewAccount(), Pin));

        Assert.Equal(unknown, invalidated);
        Assert.Equal(401, invalidated.Status);
    }

    // ---- 4) OTP hizmet engelleme ----

    [Fact]
    public async Task WrongPhoneRequests_DoNotExhaustTheRealPairsOtpAllowance()
    {
        var a = await ImportAsync();
        using var client = fixture.CreateClient();

        for (var i = 0; i < 6; i++)
        {
            // Saldırgan kurbanın TC'siyle farklı (yanlış) telefonlar dener: bunlar başka (TC, telefon) çiftleridir.
            var r = await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = FakeNationalId.CreatePhone() });
            Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        }

        var real = await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        Assert.Equal(HttpStatusCode.Accepted, real.StatusCode);
        Assert.Single(fixture.Sms.MessagesTo(a.PhoneE164)); // kurban gerçekten kod aldı
    }

    [Fact]
    public async Task OtpLimitProblems_CarryDistinctCodes()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        var a = NewAccount();

        await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        var cooldown = await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        var p = await ProblemOf(cooldown);
        Assert.Equal((429, "otp_cooldown"), (p.Status, p.Code));

        for (var i = 0; i < 4; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(61));
            await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal });
        }

        clock.Advance(TimeSpan.FromSeconds(61));
        var hourly = await ProblemOf(await client.PostAsJsonAsync("/api/auth/activation/start", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal }));
        Assert.Equal((429, "rate_limited"), (hourly.Status, hourly.Code));
    }

    // ---- 3) içe aktarma: hesap ele geçirme, KVKK ----

    [Fact]
    public async Task Import_RejectsPhoneChange_ForActiveAccounts_ButAllowsItWhilePending()
    {
        var importer = await ImporterAsync();
        var a = await ImportAsync();

        // PendingActivation: telefon düzeltmesi serbest.
        var fixedPhone = new Account(a.Code, a.NationalId, FakeNationalId.CreatePhone(), "");
        using (var form = Form(fixedPhone))
        {
            using var ok = JsonDocument.Parse(await (await importer.PostAsync("/api/members/import", form)).Content.ReadAsStringAsync());
            Assert.True(ok.RootElement.GetProperty("applied").GetBoolean());
        }

        // Aktivasyondan sonra: telefon değişikliği hata.
        using var client = fixture.CreateClient();
        var current = new Account(a.Code, a.NationalId, fixedPhone.PhoneLocal, "+90" + fixedPhone.PhoneLocal[1..]);
        await ActivateAsync(client, current);

        var changedAgain = new Account(a.Code, a.NationalId, FakeNationalId.CreatePhone(), "");
        using var form2 = Form(changedAgain);
        using var json = JsonDocument.Parse(await (await importer.PostAsync("/api/members/import", form2)).Content.ReadAsStringAsync());
        Assert.False(json.RootElement.GetProperty("applied").GetBoolean());
        var errors = json.RootElement.GetProperty("rows")[0].GetProperty("errors").EnumerateArray().Select(e => e.GetString());
        Assert.Contains("Aktif hesabı olan üyenin telefonu Excel ile değiştirilemez.", errors);
        // Ad da raporda var (önizleme tablosu için); telefon/TC yok.
        Assert.Equal("Deneme Kişi", json.RootElement.GetProperty("rows")[0].GetProperty("fullName").GetString());
        Assert.DoesNotContain(a.NationalId, json.RootElement.GetRawText());
    }

    [Fact]
    public async Task Audit_NeverContainsPersonalFieldValues_OnlyMarkers()
    {
        var name = $"Zeynep Kaplan {Guid.NewGuid():N}";
        var a = await ImportAsync(name);
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);

        var userId = (await UserOfAsync(a)).Id;
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            select coalesce(string_agg(l::text, ' '), '') from "AuditLogs" l
            where l."EntityId" = @uid or l."EntityId" in (select m."Id"::text from "Members" m where m."UserId" = @userId)
            """, connection);
        cmd.Parameters.AddWithValue("uid", userId.ToString());
        cmd.Parameters.AddWithValue("userId", userId);
        var text = (string)(await cmd.ExecuteScalarAsync())!;

        Assert.NotEmpty(text);
        Assert.DoesNotContain(name, text);
        Assert.DoesNotContain(a.PhoneLocal, text);
        Assert.DoesNotContain(a.PhoneE164, text);
        Assert.DoesNotContain(a.NationalId, text);
        Assert.Contains("<kişisel veri>", text); // oluşturma kaydında işaret var
    }

    // ---- 6) içe aktarma güvenliği ----

    private static byte[] Zip(Action<System.IO.Compression.ZipArchive> fill)
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            fill(zip);
        }

        return stream.ToArray();
    }

    private static async Task<HttpResponseMessage> PostRawAsync(HttpClient client, byte[] bytes, string path = "/api/members/import/preview")
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "kotu.xlsx");
        form.Add(new StringContent("2026-11"), "openingBalancePeriod");
        return await client.PostAsync(path, form);
    }

    private static void WriteEntry(System.IO.Compression.ZipArchive zip, string name, Action<Stream> write)
    {
        using var s = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.SmallestSize).Open();
        write(s);
    }

    [Fact]
    public async Task ZipBomb_SmallFileThatExpandsHuge_IsRejectedFastWith400()
    {
        // ~60 MB açılan, birkaç yüz KB sıkışan sayfa.
        var bytes = Zip(zip => WriteEntry(zip, "xl/worksheets/sheet1.xml", s =>
        {
            var chunk = new byte[1024 * 1024];
            Array.Fill(chunk, (byte)' ');
            for (var i = 0; i < 60; i++)
            {
                s.Write(chunk);
            }
        }));
        Assert.True(bytes.Length < 200_000);

        var client = await ImporterAsync();
        var started = DateTime.UtcNow;
        var response = await PostRawAsync(client, bytes);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task HugeDeclaredSheetDimension_IsRejectedWithoutOpeningTheSheet()
    {
        var bytes = Zip(zip =>
        {
            // Sayfa yolu paket ilişkilerinden çözülür: geçerli bir iskelet gerekir.
            WriteEntry(zip, "_rels/.rels", s => s.Write("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>"""u8));
            WriteEntry(zip, "xl/workbook.xml", s => s.Write("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="S" sheetId="1" r:id="rId1"/></sheets></workbook>"""u8));
            WriteEntry(zip, "xl/_rels/workbook.xml.rels", s => s.Write("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>"""u8));
            WriteEntry(zip, "xl/worksheets/sheet1.xml", s => s.Write("""<?xml version="1.0"?><worksheet><dimension ref="A1:G1048576"/><sheetData/></worksheet>"""u8));
        });

        var response = await PostRawAsync(await ImporterAsync(), bytes);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("5000", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TooManyZipEntries_IsRejected()
    {
        var bytes = Zip(zip =>
        {
            for (var i = 0; i < 150; i++)
            {
                WriteEntry(zip, $"x/{i}.txt", s => s.WriteByte(1));
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, (await PostRawAsync(await ImporterAsync(), bytes)).StatusCode);
    }

    [Fact]
    public async Task ImportGate_WhenFull_Returns429WithImportBusyCode()
    {
        var gate = fixture.Services.GetRequiredService<ImportGate>();
        using var l1 = gate.Enter();
        using var l2 = gate.Enter();
        var importer = await ImporterAsync();

        using var form = Form(NewAccount());
        var response = await importer.PostAsync("/api/members/import/preview", form);

        var problem = await ProblemOf(response);
        Assert.Equal((429, "import_busy"), (problem.Status, problem.Code));
        Assert.Contains("başka bir içe aktarma", problem.Detail);
    }

    // ---- refresh ailesi mutlak ömrü, cache, durum ----

    [Fact]
    public async Task RefreshFamily_HasAbsoluteLifetime_OfNinetyDays()
    {
        var a = await ImportAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        var session = await ActivateAsync(client, a);

        // Her 29 günde bir yenile: 3 yenileme (87 gün) geçer, 4.'sü (91. gün) mutlak ömür dolduğu için reddedilir.
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(TimeSpan.FromDays(29));
            var refreshed = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken });
            Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
            session = (await refreshed.Content.ReadFromJsonAsync<Session>(Web))!;
        }

        clock.Advance(TimeSpan.FromDays(4));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken })).StatusCode);
    }

    [Fact]
    public async Task PermissionCache_IsInvalidated_OnlyForPermissionRelevantChanges()
    {
        var cache = fixture.Services.GetRequiredService<PermissionCache>();
        var userId = await fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewAll]);

        var token = cache.GetToken();
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            user.FullName = "Başka Ad";
            user.AccessFailedCount = 3;
            await db.SaveChangesAsync();
        }

        Assert.False(token.HasChanged); // ad/sayaç değişimi önbelleği silmez

        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        Assert.True(token.HasChanged); // IsActive izni etkiler
    }

    [Fact]
    public async Task SystemStatus_OutsideDevelopment_ExposesOnlyStatusAndConnection()
    {
        using var client = fixture.CreateClient(); // "Testing" ortamı
        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/system/status"));
        var root = json.RootElement;

        Assert.Equal("ok", root.GetProperty("status").GetString());
        Assert.True(root.GetProperty("database").GetProperty("connected").GetBoolean());
        Assert.False(root.TryGetProperty("apiVersion", out _));
        Assert.False(root.TryGetProperty("environment", out _));
        Assert.False(root.GetProperty("database").TryGetProperty("provider", out _));
    }

    [Fact]
    public async Task AdminRole_DoesNotHaveImportPermission_AfterMigration()
    {
        var has = await WithDbAsync(db => (
            from r in db.Roles
            join c in db.RoleClaims on r.Id equals c.RoleId
            where r.Name == Roles.Admin && c.ClaimValue == Permissions.MembersRecordsImport
            select c.Id).AnyAsync());
        Assert.False(has);
    }
}
