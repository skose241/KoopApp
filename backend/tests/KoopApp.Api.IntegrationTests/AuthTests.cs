using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Auth;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Api.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class AuthTests(DatabaseFixture fixture)
{
    // Kolay-PIN kurallarına takılmayan, TC/telefonla ilgisiz örnek PIN'ler.
    private const string Pin = "739518";
    private const string OtherPin = "482916";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record UserInfo(Guid Id, string FullName);

    private sealed record Session(string TokenType, string AccessToken, string RefreshToken, UserInfo User);

    private sealed record SetupToken(string PasswordSetupToken, DateTime ExpiresAtUtc);

    private sealed record Account(string Code, string NationalId, string PhoneLocal, string PhoneE164);

    private static readonly Random Rng = new();

    private static string NewCode()
    {
        lock (Rng)
        {
            return new string(Enumerable.Range(0, 6).Select(_ => (char)('A' + Rng.Next(26))).ToArray()) + "-001";
        }
    }

    // ---- yardımcılar ----

    private static Account NewAccount()
    {
        var phone = FakeNationalId.CreatePhone();
        return new Account(NewCode(), FakeNationalId.Create(), phone, "+90" + phone[1..]);
    }

    private static MultipartFormDataContent ImportForm(Account account)
    {
        var workbook = new MemberWorkbookBuilder().AddMember(account.Code, account.NationalId, "Deneme Kişi", account.PhoneLocal, "Merkez", "0");
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(workbook.Build());
        file.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "uyeler.xlsx");
        form.Add(new StringContent("2026-11"), "openingBalancePeriod");
        return form;
    }

    private async Task<Account> ImportMemberAsync()
    {
        var importer = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsImport]));
        var account = NewAccount();
        using var form = ImportForm(account);
        var response = await importer.PostAsync("/api/members/import", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("applied").GetBoolean());
        return account;
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, string kind, Account a, string? phone = null)
        => client.PostAsJsonAsync($"/api/auth/{kind}/start", new { nationalId = a.NationalId, phoneNumber = phone ?? a.PhoneLocal });

    private static async Task<SetupToken> VerifyAsync(HttpClient client, string kind, Account a, string code)
    {
        var response = await client.PostAsJsonAsync($"/api/auth/{kind}/verify", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal, code });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SetupToken>(Web))!;
    }

    private static Task<HttpResponseMessage> VerifyRawAsync(HttpClient client, Account a, string code)
        => client.PostAsJsonAsync("/api/auth/activation/verify", new { nationalId = a.NationalId, phoneNumber = a.PhoneLocal, code });

    private static async Task<Session> SetPasswordAsync(HttpClient client, string token, string pin)
    {
        var response = await client.PostAsJsonAsync("/api/auth/password/set", new { passwordSetupToken = token, newPassword = pin });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Session>(Web))!;
    }

    /// <summary>Başlat -> SMS'ten kodu oku -> doğrula -> PIN belirle.</summary>
    private async Task<Session> ActivateAsync(HttpClient client, Account a, string pin = Pin)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await StartAsync(client, "activation", a)).StatusCode);
        var token = await VerifyAsync(client, "activation", a, fixture.Sms.LastCodeTo(a.PhoneE164));
        return await SetPasswordAsync(client, token.PasswordSetupToken, pin);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, Account a, string pin)
        => client.PostAsJsonAsync("/api/auth/login", new { nationalId = a.NationalId, password = pin });

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken)
        => client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    private static HttpClient Bearer(HttpClient client, string accessToken)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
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

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    private Task ExecuteAsync(string sql, Guid userId) => ScalarAsync<object?>(sql + " returning 1", ("id", userId));

    // ---- uçtan uca ----

    [Fact]
    public async Task ImportedMember_Activates_LogsIn_UsesProtectedEndpoint_RefreshRotates_ReuseRevokesFamily()
    {
        var a = await ImportMemberAsync();
        using var anon = fixture.CreateClient();

        // 1) Aktivasyon: TC + telefon -> SMS -> doğrulama -> PIN
        var activated = await ActivateAsync(anon, a);
        Assert.Equal("Bearer", activated.TokenType);
        Assert.Equal(AccountStatus.Active, (await UserOfAsync(a)).AccountStatus);

        // 2) Korumalı uç nokta gerçek JWT ile çalışır; izinler token'da değil, DB'den çözülür.
        using var authed = Bearer(fixture.CreateClient(), activated.AccessToken);
        var me = await authed.GetAsync("/api/members/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(a.Code, JsonDocument.Parse(await me.Content.ReadAsStringAsync()).RootElement.GetProperty("memberCode").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/members/me")).StatusCode);

        // 3) Normal giriş
        var login = await LoginAsync(anon, a, Pin);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = (await login.Content.ReadFromJsonAsync<Session>(Web))!;

        // 4) Refresh: yeni çift gelir; eski refresh token'ın yeniden kullanımı reddedilir ve ailenin TAMAMI iptal olur.
        var refreshed = await RefreshAsync(anon, session.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var second = (await refreshed.Content.ReadFromJsonAsync<Session>(Web))!;
        Assert.NotEqual(session.RefreshToken, second.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(anon, session.RefreshToken)).StatusCode); // yeniden kullanım
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(anon, second.RefreshToken)).StatusCode);  // aile iptal edildi

        // Başka bir oturum (başka aile) etkilenmez.
        var other = (await (await LoginAsync(anon, a, Pin)).Content.ReadFromJsonAsync<Session>(Web))!;
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(anon, other.RefreshToken)).StatusCode);

        var userId = (await UserOfAsync(a)).Id.ToString();
        Assert.True(await WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.RefreshTokenReuseDetected && l.EntityId == userId)));
    }

    [Fact]
    public async Task Logout_RevokesRefreshToken()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        var session = await ActivateAsync(client, a);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = session.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session.RefreshToken)).StatusCode);
        // Bilinmeyen token da 204 (idempotent).
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = "yok" })).StatusCode);
        var userId = (await UserOfAsync(a)).Id.ToString();
        Assert.True(await WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.Logout && l.EntityId == userId)));
    }

    [Fact]
    public async Task Start_ReturnsSameResponse_ForExistingAndNonExistingAccounts()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();

        var existing = await StartAsync(client, "activation", a);
        var unknownTc = await StartAsync(client, "activation", NewAccount());
        var wrongPhone = await StartAsync(client, "activation", await ImportMemberAsync(), FakeNationalId.CreatePhone());
        var wrongPurpose = await StartAsync(client, "password-reset", await ImportMemberAsync()); // henüz Active değil

        var all = new[] { existing, unknownTc, wrongPhone, wrongPurpose };
        Assert.All(all, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        Assert.Single((await Task.WhenAll(all.Select(r => r.Content.ReadAsStringAsync()))).Distinct());

        // SMS yalnızca gerçekten eşleşene gitti.
        Assert.Single(fixture.Sms.MessagesTo(a.PhoneE164));
        Assert.Contains("KoopApp doğrulama kodunuz", fixture.Sms.MessagesTo(a.PhoneE164)[0]);
    }

    // ---- OTP kuralları ----

    [Fact]
    public async Task WrongOtp_FiveTimes_InvalidatesCode_EvenIfCorrectCodeIsSentAfterwards()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        await StartAsync(client, "activation", a);
        var correct = fixture.Sms.LastCodeTo(a.PhoneE164);
        var wrong = correct == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await VerifyRawAsync(client, a, wrong)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyRawAsync(client, a, correct)).StatusCode);
    }

    [Fact]
    public async Task Otp_IsSingleUse()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        await StartAsync(client, "activation", a);
        var code = fixture.Sms.LastCodeTo(a.PhoneE164);

        await VerifyAsync(client, "activation", a, code);
        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyRawAsync(client, a, code)).StatusCode);
    }

    [Fact]
    public async Task Otp_Expires_AfterFiveMinutes()
    {
        var a = await ImportMemberAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        await StartAsync(client, "activation", a);
        var code = fixture.Sms.LastCodeTo(a.PhoneE164);

        clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyRawAsync(client, a, code)).StatusCode);
    }

    [Fact]
    public async Task Resend_RequiresCooldown_AndHourlyLimitApplies_IdenticallyForUnknownAccounts()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);

        // Hesap var olsa da olmasa da AYNI sınır (numaralandırma yok).
        foreach (var account in new[] { await ImportMemberAsync(), NewAccount() })
        {
            Assert.Equal(HttpStatusCode.Accepted, (await StartAsync(client, "activation", account)).StatusCode);

            var tooSoon = await StartAsync(client, "activation", account);
            Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
            Assert.NotNull(tooSoon.Headers.RetryAfter);

            // 5 SMS/saat: 5. isteğe kadar 61 sn arayla geçer, 6.'sı reddedilir.
            for (var i = 0; i < 4; i++)
            {
                clock.Advance(TimeSpan.FromSeconds(61));
                Assert.Equal(HttpStatusCode.Accepted, (await StartAsync(client, "activation", account)).StatusCode);
            }

            clock.Advance(TimeSpan.FromSeconds(61));
            Assert.Equal(HttpStatusCode.TooManyRequests, (await StartAsync(client, "activation", account)).StatusCode);

            clock.Advance(TimeSpan.FromHours(1));
            Assert.Equal(HttpStatusCode.Accepted, (await StartAsync(client, "activation", account)).StatusCode);
        }
    }

    // ---- PIN ----

    [Fact]
    public async Task SetPassword_RejectsWeakPins_WithoutConsumingToken_AndTokenIsSingleUse()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        await StartAsync(client, "activation", a);
        var token = await VerifyAsync(client, "activation", a, fixture.Sms.LastCodeTo(a.PhoneE164));

        // Biçim, kolay-PIN ve TC/telefon parçası kuralları: hepsi 400, jeton tüketilmez.
        foreach (var weak in new[] { "12345", "1234567", "abcdef", "111111", "123456", "198503", a.NationalId[2..8], a.PhoneE164[4..10] })
        {
            var r = await client.PostAsJsonAsync("/api/auth/password/set", new { passwordSetupToken = token.PasswordSetupToken, newPassword = weak });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }

        await SetPasswordAsync(client, token.PasswordSetupToken, Pin);
        var again = await client.PostAsJsonAsync("/api/auth/password/set", new { passwordSetupToken = token.PasswordSetupToken, newPassword = OtherPin });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, a, Pin)).StatusCode);
    }

    [Fact]
    public async Task SetupToken_Expires_AfterTenMinutes()
    {
        var a = await ImportMemberAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        await StartAsync(client, "activation", a);
        var token = await VerifyAsync(client, "activation", a, fixture.Sms.LastCodeTo(a.PhoneE164));

        clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        var r = await client.PostAsJsonAsync("/api/auth/password/set", new { passwordSetupToken = token.PasswordSetupToken, newPassword = Pin });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Login_Fails_ForUnknownTc_WrongPin_AndPendingAccount_WithSameResponse()
    {
        var pending = await ImportMemberAsync();
        var active = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, active);

        var responses = new[]
        {
            await LoginAsync(client, NewAccount(), Pin),
            await LoginAsync(client, active, OtherPin),
            await LoginAsync(client, pending, Pin),
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        // Gövde aynı (izleme kimliği hariç): başlık/durum ayırt edici bilgi taşımaz.
        var titles = await Task.WhenAll(responses.Select(async r => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("title").GetString()));
        Assert.Single(titles.Distinct());
    }

    [Fact]
    public async Task FiveWrongPins_LockThatTcIpPair_EvenForTheCorrectPin()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, a, OtherPin)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client, a, OtherPin)).StatusCode); // 5. yanlış: (TC, IP) kilidi
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client, a, Pin)).StatusCode);      // doğru PIN bile geçmez

        var userId = (await UserOfAsync(a)).Id.ToString();
        Assert.True(await WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.LoginFailed && l.EntityId == userId)));
        // Çift kilidi tek başına "hesap kilidi" değildir: ardışık kilit sayacına/denetim olayına dokunmaz.
        Assert.False(await WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.AccountLocked && l.EntityId == userId)));
        Assert.Equal(0, (await UserOfAsync(a)).ConsecutiveLockoutCount);
    }

    /// <summary>TC başına geniş sınırı (farklı IP'lerden) bir kez doldurur: 30 yanlış, her biri ayrı IP.</summary>
    private static async Task TripNationalIdLimitAsync(HttpClient client, Account a, int round)
    {
        for (var i = 0; i < AuthPolicy.MaxFailedPasswordAttemptsPerNationalId; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new { nationalId = a.NationalId, password = OtherPin }),
            };
            request.Headers.Add(HeaderClientIpResolver.HeaderName, $"10.{round}.0.{i}");
            await client.SendAsync(request);
        }
    }

    [Fact]
    public async Task ThreeConsecutiveNationalIdLockouts_InvalidatePin_UntilOtpReset()
    {
        var a = await ImportMemberAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        await ActivateAsync(client, a);
        var userId = (await UserOfAsync(a)).Id;

        for (var round = 1; round <= 3; round++)
        {
            await TripNationalIdLimitAsync(client, a, round);
            clock.Advance(AuthPolicy.NationalIdLockoutDuration + TimeSpan.FromMinutes(1)); // TC kilidi dolsun (sahte saat)
            Assert.Equal(round, (await UserOfAsync(a)).ConsecutiveLockoutCount);
        }

        // 3. kilitlemeden sonra: kilit süresi dolsa bile doğru PIN geçmez; yanıt diğer hatalı girişlerle AYNI 401 (durum sızdırılmaz).
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, a, Pin)).StatusCode);
        Assert.Equal(AccountStatus.PasswordResetRequired, (await UserOfAsync(a)).AccountStatus);
        Assert.True(await WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.PinInvalidated && l.EntityId == userId.ToString())));

        // Tek çıkış: şifremi unuttum (OTP).
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Accepted, (await StartAsync(client, "password-reset", a)).StatusCode);
        var token = await VerifyAsync(client, "password-reset", a, fixture.Sms.LastCodeTo(a.PhoneE164));
        await SetPasswordAsync(client, token.PasswordSetupToken, OtherPin);

        Assert.Equal(AccountStatus.Active, (await UserOfAsync(a)).AccountStatus);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, a, OtherPin)).StatusCode);
        Assert.Equal(0, (await UserOfAsync(a)).ConsecutiveLockoutCount);
    }

    [Fact]
    public async Task SuccessfulLogin_ResetsConsecutiveLockoutCount()
    {
        var a = await ImportMemberAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        await ActivateAsync(client, a);

        await TripNationalIdLimitAsync(client, a, 1);

        Assert.Equal(1, (await UserOfAsync(a)).ConsecutiveLockoutCount);
        clock.Advance(AuthPolicy.NationalIdLockoutDuration + TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, a, Pin)).StatusCode);
        Assert.Equal(0, (await UserOfAsync(a)).ConsecutiveLockoutCount);
    }

    [Fact]
    public async Task PasswordReset_RevokesOldRefreshTokens_AndOldPinStopsWorking()
    {
        var a = await ImportMemberAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        var session = await ActivateAsync(client, a);

        clock.Advance(TimeSpan.FromMinutes(2)); // yeniden gönderme bekleme süresi
        await StartAsync(client, "password-reset", a);
        var token = await VerifyAsync(client, "password-reset", a, fixture.Sms.LastCodeTo(a.PhoneE164));
        await SetPasswordAsync(client, token.PasswordSetupToken, OtherPin);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, a, Pin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, a, OtherPin)).StatusCode);
        var userId = (await UserOfAsync(a)).Id.ToString();
        Assert.True(await WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.PasswordReset && l.EntityId == userId)));
    }

    [Fact]
    public async Task ActivationCode_IsNotSent_ToAlreadyActiveAccount_ButResponseIsStillAccepted()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);
        var before = fixture.Sms.MessagesTo(a.PhoneE164).Count;

        using var later = fixture.CreateClientWith(new MutableTimeProvider(DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.Equal(HttpStatusCode.Accepted, (await StartAsync(later, "activation", a)).StatusCode);
        Assert.Equal(before, fixture.Sms.MessagesTo(a.PhoneE164).Count);
    }

    // ---- pasif kullanıcı, süre dolumu, hız sınırı ----

    [Fact]
    public async Task InactiveUser_CannotLogin_OrRefresh_AndHasNoPermissions()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        var session = await ActivateAsync(client, a);
        var userId = (await UserOfAsync(a)).Id;

        await ExecuteAsync("""update "Users" set "IsActive" = false where "Id" = @id""", userId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, a, Pin)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session.RefreshToken)).StatusCode);

        // Elde kalan access token imza olarak geçerli olsa da izinler boş olduğundan korumalı uç 403 verir.
        using var authed = Bearer(fixture.CreateClient(), session.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await authed.GetAsync("/api/members/me")).StatusCode);
    }

    [Fact]
    public async Task AccessToken_Expires_AfterFifteenMinutes_AndGarbageTokenIsRejected()
    {
        var a = await ImportMemberAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        var session = await ActivateAsync(client, a);
        Bearer(client, session.AccessToken);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me/permissions")).StatusCode);
        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me/permissions")).StatusCode);

        using var garbage = Bearer(fixture.CreateClient(), "bu.bir.jwt.degil");
        Assert.Equal(HttpStatusCode.Unauthorized, (await garbage.GetAsync("/api/me/permissions")).StatusCode);
    }

    [Fact]
    public async Task RefreshToken_Expires_AfterThirtyDays()
    {
        var a = await ImportMemberAsync();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        using var client = fixture.CreateClientWith(clock);
        var session = await ActivateAsync(client, a);

        clock.Advance(TimeSpan.FromDays(30) + TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task AuthEndpoints_AreRateLimited_PerIp()
    {
        using var client = fixture.CreateClientWith(overrides: [new("RateLimiting:Auth:PermitLimit", "3")]);

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            codes.Add((await client.PostAsJsonAsync("/api/auth/login", new { nationalId = FakeNationalId.Create(), password = Pin })).StatusCode);
        }

        Assert.Equal(3, codes.Count(c => c == HttpStatusCode.Unauthorized));
        Assert.Equal(2, codes.Count(c => c == HttpStatusCode.TooManyRequests));
    }

    // ---- personel (üye olmayan), bootstrap admin ----

    [Fact]
    public async Task Staff_WithoutMemberRecord_ActivatesAndLogsInWithTc()
    {
        var a = NewAccount();
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var protector = scope.ServiceProvider.GetRequiredService<INationalIdProtector>();
            var role = new ApplicationRole($"TestRole-{Guid.NewGuid():N}", "Test");
            role.NormalizedName = role.Name!.ToUpperInvariant();
            var staff = new ApplicationUser
            {
                UserName = $"staff-{Guid.NewGuid():N}",
                FullName = "Personel Deneme",
                PhoneNumber = a.PhoneE164,
                NationalIdEncrypted = protector.Encrypt(a.NationalId),
                NationalIdHash = protector.ComputeLookupHash(a.NationalId),
                AccountStatus = AccountStatus.PendingActivation,
            };
            staff.NormalizedUserName = staff.UserName.ToUpperInvariant();
            db.Roles.Add(role);
            db.Users.Add(staff);
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = staff.Id, RoleId = role.Id });
            db.RoleClaims.Add(new IdentityRoleClaim<Guid> { RoleId = role.Id, ClaimType = PermissionClaimTypes.Permission, ClaimValue = Permissions.MilkRecordsViewAll });
            await db.SaveChangesAsync();
        }

        using var client = fixture.CreateClient();
        await ActivateAsync(client, a);
        var login = (await (await LoginAsync(client, a, Pin)).Content.ReadFromJsonAsync<Session>(Web))!;

        using var authed = Bearer(fixture.CreateClient(), login.AccessToken);
        var permissions = await authed.GetFromJsonAsync<JsonElement>("/api/me/permissions");
        Assert.Contains(Permissions.MilkRecordsViewAll, permissions.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        Assert.False(await WithDbAsync(db => db.Members.AnyAsync(m => m.UserId == login.User.Id)));
    }

    [Fact]
    public async Task BootstrapAdmin_IsCreatedOnce_PendingWithoutPassword_AndActivatesWithAdminPermissions()
    {
        var tc = FakeNationalId.Create();
        var phone = FakeNationalId.CreatePhone();
        var options = Options.Create(new BootstrapAdminOptions { NationalId = tc, PhoneNumber = phone, FullName = "Bootstrap Admin" });

        // Ortak veritabanı: diğer test sınıfları (kullanıcı yönetimi) Admin rolüne sahip kişiler yaratmış olabilir; seeder "zaten bir admin var"
        // görüp çıkmasın diye Admin rol atamaları test süresince park edilir ve sonunda geri konur.
        var parked = await WithDbAsync(async db =>
        {
            var adminRoleId = await db.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id).SingleAsync();
            var rows = await db.UserRoles.AsNoTracking().Where(ur => ur.RoleId == adminRoleId).ToListAsync();
            await db.UserRoles.Where(ur => ur.RoleId == adminRoleId).ExecuteDeleteAsync();
            return rows;
        });

        try
        {
            await BootstrapAdminAssertionsAsync(tc, phone, options);
        }
        finally
        {
            await WithDbAsync(async db =>
            {
                db.UserRoles.AddRange(parked.Select(r => new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = r.UserId, RoleId = r.RoleId }));
                await db.SaveChangesAsync();
                return 0;
            });
        }
    }

    private async Task BootstrapAdminAssertionsAsync(string tc, string phone, IOptions<BootstrapAdminOptions> options)
    {
        for (var i = 0; i < 2; i++) // idempotent: ikinci çalıştırma yeni hesap açmaz
        {
            await using var scope = fixture.CreateScope();
            var seeder = new BootstrapAdminSeeder(
                scope.ServiceProvider.GetRequiredService<KoopAppDbContext>(), options,
                scope.ServiceProvider.GetRequiredService<INationalIdProtector>(),
                scope.ServiceProvider.GetRequiredService<ILookupNormalizer>(), NullLogger<BootstrapAdminSeeder>.Instance);
            await seeder.SeedAsync();
        }

        var a = new Account("-", tc, phone, "+90" + phone[1..]);
        var admin = await UserOfAsync(a);
        Assert.Null(admin.PasswordHash);
        Assert.Equal(AccountStatus.PendingActivation, admin.AccountStatus);
        Assert.Equal(1, await WithDbAsync(db => db.UserRoles.CountAsync(ur => db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.Admin))));

        using var client = fixture.CreateClient();
        var session = await ActivateAsync(client, a);
        using var authed = Bearer(fixture.CreateClient(), session.AccessToken);
        var permissions = await authed.GetFromJsonAsync<JsonElement>("/api/me/permissions");
        Assert.Contains(Permissions.UsersRolesManage, permissions.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public void DevelopmentBootstrapValues_AreAlgorithmValid_FakeIdentity()
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json")).Build();
        Assert.True(KoopApp.Domain.Members.NationalIdValidator.IsValid(config["Bootstrap:Admin:NationalId"]));
        Assert.True(KoopApp.Domain.Members.TurkishMobileNumber.TryNormalize(config["Bootstrap:Admin:PhoneNumber"], out _));
    }

    // ---- gizlilik ----

    [Fact]
    public async Task AuditAndOtpTables_NeverContain_Tc_Pin_OtpCode_OrTokens()
    {
        var a = await ImportMemberAsync();
        using var client = fixture.CreateClient();
        await StartAsync(client, "activation", a);
        var code = fixture.Sms.LastCodeTo(a.PhoneE164);
        var setup = await VerifyAsync(client, "activation", a, code);
        var session = await SetPasswordAsync(client, setup.PasswordSetupToken, Pin);
        await LoginAsync(client, a, OtherPin); // başarısız giriş
        await LoginAsync(client, a, Pin);
        await RefreshAsync(client, session.RefreshToken);

        var userId = (await UserOfAsync(a)).Id;
        var auditText = await ScalarAsync<string>(
            """select coalesce(string_agg(l::text, ' '), '') from "AuditLogs" l where l."EntityId" = @id or l."ActorUserId" = @uid""",
            ("id", userId.ToString()), ("uid", userId));
        Assert.NotEmpty(auditText);
        foreach (var secret in new[] { a.NationalId, setup.PasswordSetupToken, session.RefreshToken, session.AccessToken })
        {
            Assert.DoesNotContain(secret, auditText);
        }

        // PIN/OTP kısa dizelerdir; JSON değeri olarak (tırnaklı) aranır.
        Assert.DoesNotContain($"\"{Pin}\"", auditText);
        Assert.DoesNotContain($"\"{OtherPin}\"", auditText);
        Assert.DoesNotContain($"\"{code}\"", auditText);

        // OTP/refresh tabloları ve Users satırı da kodu/TC'yi/token'ı açık tutmaz.
        var otpText = await ScalarAsync<string>("""select coalesce(string_agg(c::text, ' '), '') from "OtpChallenges" c where c."UserId" = @uid""", ("uid", userId));
        Assert.DoesNotContain(a.NationalId, otpText);
        Assert.DoesNotContain(code, otpText);
        Assert.DoesNotContain(setup.PasswordSetupToken, otpText);
        Assert.DoesNotContain(session.RefreshToken, await ScalarAsync<string>("""select coalesce(string_agg(t::text, ' '), '') from "RefreshTokens" t where t."UserId" = @uid""", ("uid", userId)));
        Assert.DoesNotContain(a.NationalId, await ScalarAsync<string>("""select u::text from "Users" u where u."Id" = @uid""", ("uid", userId)));

        // Beklenen olaylar yazılmış.
        var actions = await WithDbAsync(db => db.AuditLogs.Where(l => l.EntityId == userId.ToString() && l.EntityType == "ApplicationUser").Select(l => l.Action).ToListAsync());
        Assert.Contains(AuditActions.ActivationCompleted, actions);
        Assert.Contains(AuditActions.LoginSucceeded, actions);
        Assert.Contains(AuditActions.LoginFailed, actions);
    }

    [Fact]
    public async Task Import_Rejects_TcOwnedByNonMemberUser()
    {
        var a = NewAccount();
        await using (var scope = fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KoopAppDbContext>();
            var protector = scope.ServiceProvider.GetRequiredService<INationalIdProtector>();
            var name = $"staff-{Guid.NewGuid():N}";
            db.Users.Add(new ApplicationUser
            {
                UserName = name,
                NormalizedUserName = name.ToUpperInvariant(),
                NationalIdEncrypted = protector.Encrypt(a.NationalId),
                NationalIdHash = protector.ComputeLookupHash(a.NationalId),
            });
            await db.SaveChangesAsync();
        }

        var importer = fixture.CreateClient(await fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsImport]));
        using var form = ImportForm(a);
        var response = await importer.PostAsync("/api/members/import", form);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.GetProperty("applied").GetBoolean());
        Assert.False(await WithDbAsync(db => db.Members.AnyAsync(m => m.MemberCode == a.Code)));
    }
}
