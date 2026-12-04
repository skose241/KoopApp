using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Persistence.Demo;
using KoopApp.Domain.Members;
using KoopApp.Domain.Milk;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace KoopApp.Api.Tests;

public class BootstrapBoardConfigurationTests
{
    private static BootstrapBoardOptions Board(string tc = "10000001136", string phone = "05550000002", string name = "Kurul")
        => new() { NationalId = tc, PhoneNumber = phone, FullName = name };

    private static BootstrapAdminOptions Admin(string tc = "10000000078", string phone = "05550000001")
        => new() { NationalId = tc, PhoneNumber = phone, FullName = "Admin" };

    [Fact]
    public void EmptyConfiguration_IsAccepted() => BootstrapBoardSeeder.ValidateConfiguration(new BootstrapBoardOptions(), Admin());

    [Fact]
    public void ValidAndDistinctFromAdmin_IsAccepted() => BootstrapBoardSeeder.ValidateConfiguration(Board(), Admin());

    [Fact]
    public void SameNationalIdAsAdmin_IsRejected_WithoutLeakingValues()
    {
        var ex = Assert.Throws<StartupConfigurationException>(() => BootstrapBoardSeeder.ValidateConfiguration(Board(tc: "10000000078"), Admin()));
        Assert.DoesNotContain("10000000078", ex.Message);
    }

    [Theory]
    [InlineData("05550000001")]
    [InlineData("+905550000001")]
    [InlineData("0555 000 00 01")]
    public void SamePhoneAsAdmin_IsRejected_InAnyFormat(string phone)
        => Assert.Throws<StartupConfigurationException>(() => BootstrapBoardSeeder.ValidateConfiguration(Board(phone: phone), Admin()));

    [Fact]
    public void PartialOrInvalid_IsRejected()
    {
        Assert.Throws<StartupConfigurationException>(() => BootstrapBoardSeeder.ValidateConfiguration(Board(tc: "12345678901"), Admin()));
        Assert.Throws<StartupConfigurationException>(() => BootstrapBoardSeeder.ValidateConfiguration(Board(phone: "123"), Admin()));
        Assert.Throws<StartupConfigurationException>(() => BootstrapBoardSeeder.ValidateConfiguration(Board(name: " "), Admin()));
    }

    [Fact]
    public void DevelopmentSettings_AreFakeAlgorithmValid_AndDistinctFromAdmin()
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json")).Build();
        var board = config.GetSection("Bootstrap:Board").Get<BootstrapBoardOptions>()!;
        var admin = config.GetSection("Bootstrap:Admin").Get<BootstrapAdminOptions>()!;
        Assert.True(NationalIdValidator.IsValid(board.NationalId));
        BootstrapBoardSeeder.ValidateConfiguration(board, admin);
        Assert.True(config.GetValue<bool>("DemoData:Enabled"));
    }

    [Fact]
    public void BaseSettings_HaveDemoDisabled_AndEmptyBoard()
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json")).Build();
        Assert.False(config.GetValue<bool>("DemoData:Enabled"));
        Assert.True(string.IsNullOrEmpty(config["Bootstrap:Board:NationalId"]));
    }
}

public class DemoDataProductionGuardTests
{
    [Fact]
    public void Production_DoesNotStart_WhenDemoDataEnabled()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
            [
                new("NationalId:HashKey", "birim-test-icin-anahtar-0123456789abcdef-0123"),
                new("Jwt:SigningKey", "birim-test-icin-jwt-anahtari-0123456789abcdef-01"),
                new("DemoData:Enabled", "true"),
            ]));
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var text = string.Join(" | ", Chain(ex));
        Assert.Contains("DemoData:Enabled", text);
    }

    private static IEnumerable<string> Chain(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException!)
        {
            yield return e.Message;
        }
    }
}

public class DemoDataPlanTests
{
    private static readonly DateOnly[] SampleDays =
        Enumerable.Range(0, 400).Select(i => new DateOnly(2026, 1, 1).AddDays(i)).ToArray();

    [Fact]
    public void Identities_AreAlgorithmValid_Distinct_AndFake()
    {
        var all = DemoDataSeeder.Staff.Select(s => (s.NationalId, s.Phone)).Concat(DemoDataSeeder.Farmers.Select(f => (f.NationalId, f.Phone))).ToList();
        Assert.All(all, p =>
        {
            Assert.True(NationalIdValidator.IsValid(p.NationalId));
            Assert.True(TurkishMobileNumber.TryNormalize(p.Phone, out _));
            Assert.StartsWith("0555000", p.Phone);
        });
        Assert.Equal(all.Count, all.Select(p => p.NationalId).Distinct().Count());
        Assert.Equal(all.Count, all.Select(p => p.Phone).Distinct().Count());
        Assert.Equal(DemoDataPlan.MemberCount, DemoDataSeeder.Farmers.Count);
        Assert.All(DemoDataSeeder.Farmers, f => Assert.StartsWith(DemoDataSeeder.MemberCodePrefix, f.Code));
    }

    [Fact]
    public void MilkEntries_AreDeterministic_InRange_AndNeverToday()
    {
        var today = new DateOnly(2026, 12, 4);
        var first = DemoDataPlan.MilkEntries(today);
        var second = DemoDataPlan.MilkEntries(today);
        Assert.Equal(first, second);
        Assert.All(first, e =>
        {
            Assert.InRange(e.Kg, 15m, 60m);
            Assert.True(e.Date < today);
            Assert.InRange(e.MemberIndex, 0, DemoDataPlan.MemberCount - 1);
        });
        Assert.Equal(first.Count, first.Select(e => (e.MemberIndex, e.Date, e.Shift)).Distinct().Count());
        Assert.True(first.Min(e => e.Date) <= today.AddDays(-DemoDataPlan.MinMilkDays));
        Assert.Equal(today.AddDays(-1), first.Max(e => e.Date));
    }

    [Fact]
    public void Prices_AreValid_HaveFutureAndCancelledExamples_AndNoDuplicateActive()
    {
        var today = new DateOnly(2026, 12, 4);
        var prices = DemoDataPlan.Prices(today);
        Assert.All(prices, p => Assert.InRange(p.UnitPrice, 0.0001m, ProductRules.MaxUnitPrice));
        Assert.Contains(prices, p => p.ProductCode == WellKnownProducts.MilkCode && p.EffectiveFrom == new DateOnly(2027, 1, 1) && !p.Cancelled);
        Assert.Contains(prices, p => p.Cancelled);
        Assert.Equal(prices.Count(p => !p.Cancelled), prices.Where(p => !p.Cancelled).Select(p => (p.ProductCode, p.EffectiveFrom)).Distinct().Count());
        Assert.All(DemoDataPlan.Products, prod => Assert.Contains(prices, p => p.ProductCode == prod.Code));
        Assert.Contains(DemoDataPlan.Products, p => p.Category == ProductCategory.Feed);
        Assert.Equal(2, DemoDataPlan.Products.Count(p => p.Category == ProductCategory.Feed));
        Assert.All(prices.Select(p => p.EffectiveFrom), d => Assert.True(d >= today.AddMonths(-7)));
    }

    [Fact]
    public void LastCompletedMonth_IsCalculatedInTwoPeriods_ForEveryDayOfTheYear()
    {
        foreach (var today in SampleDays)
        {
            var month = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
            var prices = DemoDataPlan.Prices(today).Where(p => p.ProductCode == WellKnownProducts.MilkCode && !p.Cancelled)
                .Select(p => new MilkPrice(p.EffectiveFrom, p.UnitPrice)).ToList();
            var days = DemoDataPlan.MilkEntries(today)
                .Where(e => e.Date.Year == month.Year && e.Date.Month == month.Month)
                .GroupBy(e => e.Date).Select(g => new DailyMilk(g.Key, g.Sum(x => x.Kg))).ToList();

            Assert.Equal(DateTime.DaysInMonth(month.Year, month.Month), days.Count); // son tamamlanan ay eksiksiz
            var earning = MilkEarningsCalculator.Monthly(month, days, prices);
            Assert.Equal(2, earning.Periods.Count);
            Assert.False(earning.HasUnpricedMilk);
            Assert.Equal(new DateOnly(month.Year, month.Month, 16), earning.Periods[1].PriceEffectiveFrom);
            Assert.True(earning.GrossAmount > 0m);
        }
    }
}
