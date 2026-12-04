using System.Net;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Milk.Records;
using KoopApp.Api.Features.Milk.Reports;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class MilkViewTests(DatabaseFixture fixture) : MilkTestBase(fixture)
{
    // Geçmiş bir ay: diğer testlerin kayıtlarıyla (bugün/dün/son aylar) karışmaz.
    private static readonly DateOnly Nov = new(2019, 11, 1);

    private static DateOnly N(int day) => new(2019, 11, day);

    private async Task<MemberInfo> MemberWithMilkAsync()
    {
        await ResetMilkPricesAsync();
        await AddMilkPriceAsync(new DateOnly(2019, 1, 1), 10m);
        await AddMilkPriceAsync(N(16), 20m);
        var member = await NewMemberAsync();
        await InsertRecordAsync(member.MemberId, N(14), MilkShift.Morning, 100m);
        await InsertRecordAsync(member.MemberId, N(14), MilkShift.Evening, 50m);
        await InsertRecordAsync(member.MemberId, N(16), MilkShift.Morning, 30m);
        return member;
    }

    [Fact]
    public async Task Monthly_GroupsByPricePeriod_AndRoundsEachGroup()
    {
        var member = await MemberWithMilkAsync();
        var accounting = await ClientAsync(Roles.Accounting);

        var dto = await ReadAsync<MilkMonthlyDto>(await accounting.GetAsync($"/api/milk/monthly?month=2019-11&memberId={member.MemberId}"));

        Assert.Equal(180m, dto.TotalKg);
        Assert.Equal(150m * 10m + 30m * 20m, dto.GrossEarnings);
        Assert.Equal(2, dto.PricePeriods.Count);
        Assert.False(dto.HasUnpricedMilk);
        Assert.Null(dto.Warning);
        Assert.Equal(2, dto.Days.Count);
    }

    [Fact]
    public async Task Monthly_UnpricedDay_IsReportedAsWarning()
    {
        await ResetMilkPricesAsync();
        await AddMilkPriceAsync(N(15), 10m);
        var member = await NewMemberAsync();
        await InsertRecordAsync(member.MemberId, N(3), MilkShift.Morning, 40m);
        await InsertRecordAsync(member.MemberId, N(20), MilkShift.Morning, 10m);

        var dto = await ReadAsync<MilkMonthlyDto>(await (await ClientAsync(Roles.Board)).GetAsync($"/api/milk/monthly?month=2019-11&memberId={member.MemberId}"));

        Assert.True(dto.HasUnpricedMilk);
        Assert.Equal([N(3)], dto.UnpricedDates);
        Assert.Equal(100m, dto.GrossEarnings);
        Assert.NotNull(dto.Warning);
        Assert.Null(dto.Days.Single(d => d.Date == N(3)).GrossAmount);
    }

    [Fact]
    public async Task Daily_ReturnsShiftBreakdown_AndInformationalAmount()
    {
        var member = await MemberWithMilkAsync();

        var dto = await ReadAsync<MilkDailyDto>(await (await ClientAsync(Roles.Employee))
            .GetAsync($"/api/milk/daily?from=2019-11-14&to=2019-11-16&memberId={member.MemberId}"));

        var day14 = dto.Days.Single(d => d.Date == N(14));
        Assert.Equal((100m, 50m, 150m, 1500m), (day14.MorningKg, day14.EveningKg, day14.TotalKg, day14.GrossAmount!.Value));
        Assert.Equal(600m, dto.Days.Single(d => d.Date == N(16)).GrossAmount);
        Assert.Equal(180m, dto.TotalKg);
    }

    [Fact]
    public async Task MonthlyTotals_ListsEachMemberWithTheirRoundedAmount()
    {
        var member = await MemberWithMilkAsync();

        var totals = await ReadAsync<MilkMonthlyTotalsDto>(await (await ClientAsync(Roles.Accounting)).GetAsync("/api/milk/monthly-totals?month=2019-11"));

        var row = Assert.Single(totals.Members, m => m.MemberId == member.MemberId);
        Assert.Equal(180m, row.TotalKg);
        Assert.Equal(2100m, row.GrossEarnings);
        Assert.True(totals.GrossEarnings >= row.GrossEarnings);
    }

    [Theory]
    [InlineData("2019-13")]
    [InlineData("kasim")]
    [InlineData("2019-11-01")]
    public async Task Monthly_BadMonthText_Is400(string month)
        => Assert.Equal(HttpStatusCode.BadRequest, (await (await ClientAsync(Roles.Accounting)).GetAsync($"/api/milk/monthly?month={month}&memberId={Guid.NewGuid()}")).StatusCode);

    [Fact]
    public async Task List_FiltersPagesAndReturnsTotalKgOfTheWholeFilter()
    {
        var member = await MemberWithMilkAsync();
        var client = await ClientAsync(Roles.Employee);
        var url = $"/api/milk/records?from=2019-11-01&to=2019-11-30&memberId={member.MemberId}";

        var all = await ReadAsync<MilkRecordPage>(await client.GetAsync(url));
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(180m, all.TotalKg);
        // Tarih azalan; aynı günde Sabah/Akşam sırası sabit (Evening metin olarak önce).
        Assert.Equal([N(16), N(14), N(14)], all.Items.Select(i => i.Date));

        var page = await ReadAsync<MilkRecordPage>(await client.GetAsync(url + "&page=2&pageSize=2"));
        Assert.Single(page.Items);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(180m, page.TotalKg); // toplam sayfaya değil filtreye ait

        var evening = await ReadAsync<MilkRecordPage>(await client.GetAsync(url + "&shift=Evening"));
        Assert.Equal(50m, evening.TotalKg);
    }

    [Theory]
    [InlineData("from=2019-11-01&to=2019-11-30&pageSize=500")]
    [InlineData("from=2019-11-01&to=2019-11-30&page=0")]
    [InlineData("from=2019-11-01&to=2018-01-01")]
    public async Task List_BadParameters_Are400(string query)
        => Assert.Equal(HttpStatusCode.BadRequest, (await (await ClientAsync(Roles.Employee)).GetAsync($"/api/milk/records?{query}")).StatusCode);

    [Fact]
    public async Task List_TooWideRange_Is400()
        => Assert.Equal(HttpStatusCode.BadRequest, (await (await ClientAsync(Roles.Employee)).GetAsync("/api/milk/records?from=2017-01-01&to=2019-11-30")).StatusCode);

    [Fact]
    public async Task StaffViews_AreForbidden_ForAdminFarmerCashier()
    {
        foreach (var role in new[] { Roles.Admin, Roles.Farmer, Roles.Cashier })
        {
            var client = await ClientAsync(role);
            foreach (var path in new[]
            {
                "/api/milk/records?from=2019-11-01&to=2019-11-30",
                "/api/milk/daily?from=2019-11-01&to=2019-11-30",
                $"/api/milk/monthly?month=2019-11&memberId={Guid.NewGuid()}",
                "/api/milk/monthly-totals?month=2019-11",
            })
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
            }
        }
    }

    // ---------- Çiftçi: yalnızca kendi verisi ----------

    [Fact]
    public async Task Farmer_SeesOnlyOwnMilk_AndNeverAnotherMembersEvenWithAnId()
    {
        var mine = await MemberWithMilkAsync();
        var other = await NewMemberAsync();
        await InsertRecordAsync(other.MemberId, N(14), MilkShift.Morning, 999m);
        var farmer = Fixture.CreateClient(mine.UserId);

        var daily = await ReadAsync<MilkDailyDto>(await farmer.GetAsync("/api/milk/me/daily?from=2019-11-01&to=2019-11-30"));
        Assert.Equal(180m, daily.TotalKg);
        Assert.Equal(mine.MemberId, daily.MemberId);

        var monthly = await ReadAsync<MilkMonthlyDto>(await farmer.GetAsync("/api/milk/me/monthly?month=2019-11"));
        Assert.Equal(mine.MemberId, monthly.MemberId);
        Assert.Equal(2100m, monthly.GrossEarnings);

        // Personel uçları çiftçiye kapalı; memberId ile başkasının verisi alınamaz.
        Assert.Equal(HttpStatusCode.Forbidden, (await farmer.GetAsync($"/api/milk/daily?from=2019-11-01&to=2019-11-30&memberId={other.MemberId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await farmer.GetAsync($"/api/milk/records?from=2019-11-01&to=2019-11-30&memberId={other.MemberId}")).StatusCode);
    }

    [Fact]
    public async Task MeEndpoints_AreForbiddenForAdmin_AndNotFoundForAStaffUserWithoutMembership()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await (await ClientAsync(Roles.Admin)).GetAsync("/api/milk/me/daily?from=2019-11-01&to=2019-11-30")).StatusCode);

        var noMembership = Fixture.CreateClient(await Fixture.CreateUserWithPermissionsAsync([Permissions.MilkRecordsViewOwn]));
        var response = await noMembership.GetAsync("/api/milk/me/monthly?month=2019-11");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
