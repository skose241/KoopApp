using KoopApp.Domain.Milk;

namespace KoopApp.Domain.Tests;

public class MilkRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    [Theory]
    [InlineData("54.10", MilkRules.QuantityCheck.Valid)]
    [InlineData("0.01", MilkRules.QuantityCheck.Valid)]
    [InlineData("2000", MilkRules.QuantityCheck.Valid)]
    [InlineData("2000.01", MilkRules.QuantityCheck.TooLarge)]
    [InlineData("5400", MilkRules.QuantityCheck.TooLarge)]
    [InlineData("0", MilkRules.QuantityCheck.NotPositive)]
    [InlineData("-5", MilkRules.QuantityCheck.NotPositive)]
    [InlineData("10.123", MilkRules.QuantityCheck.TooManyDecimals)]
    [InlineData("0.001", MilkRules.QuantityCheck.TooManyDecimals)]
    public void CheckQuantity(string kg, MilkRules.QuantityCheck expected)
        => Assert.Equal(expected, MilkRules.CheckQuantity(decimal.Parse(kg, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Employee_CanEnterTodayAndYesterday_Only()
    {
        Assert.Equal(EntryDateCheck.Allowed, MilkRules.CheckEntryDate(Today, Today, canBackdate: false));
        Assert.Equal(EntryDateCheck.Allowed, MilkRules.CheckEntryDate(Today.AddDays(-1), Today, canBackdate: false));
        Assert.Equal(EntryDateCheck.TooOldForEmployee, MilkRules.CheckEntryDate(Today.AddDays(-2), Today, canBackdate: false));
    }

    [Fact]
    public void Accounting_CanBackdateAnyDay_ButNeverTheFuture()
    {
        Assert.Equal(EntryDateCheck.Allowed, MilkRules.CheckEntryDate(Today.AddYears(-3), Today, canBackdate: true));
        Assert.Equal(EntryDateCheck.InFuture, MilkRules.CheckEntryDate(Today.AddDays(1), Today, canBackdate: true));
        Assert.Equal(EntryDateCheck.InFuture, MilkRules.CheckEntryDate(Today.AddDays(1), Today, canBackdate: false));
    }

    [Fact]
    public void OwnSameDayEdit_RequiresSameUser_AndTheDayTheRecordWasEntered()
    {
        var me = Guid.NewGuid();
        var created = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc); // Türkiye'de 4 Aralık 13:00

        Assert.True(MilkRules.IsOwnSameDayEdit(me, me, created, Today));
        Assert.False(MilkRules.IsOwnSameDayEdit(me, Guid.NewGuid(), created, Today)); // başkasının kaydı
        Assert.False(MilkRules.IsOwnSameDayEdit(null, me, created, Today)); // cihaz kaydı
        Assert.False(MilkRules.IsOwnSameDayEdit(me, me, created, Today.AddDays(1))); // ertesi gün
    }

    [Fact]
    public void OwnSameDayEdit_UsesTurkeyDay_NotUtcDay()
    {
        var me = Guid.NewGuid();
        // 3 Aralık 22:30 UTC = Türkiye'de 4 Aralık 01:30: kayıt Türkiye'ye göre 4 Aralık'ta girilmiştir.
        var createdLateUtc = new DateTime(2026, 12, 3, 22, 30, 0, DateTimeKind.Utc);

        Assert.True(MilkRules.IsOwnSameDayEdit(me, me, createdLateUtc, new DateOnly(2026, 12, 4)));
        Assert.False(MilkRules.IsOwnSameDayEdit(me, me, createdLateUtc, new DateOnly(2026, 12, 3)));
    }
}

public class TurkeyTimeTests
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    [InlineData("2026-12-03T20:59:59Z", "2026-12-03")] // Türkiye 23:59:59
    [InlineData("2026-12-03T21:00:00Z", "2026-12-04")] // Türkiye 00:00:00
    [InlineData("2026-07-15T21:00:00Z", "2026-07-16")] // yazın da +03 (2016'dan beri yaz saati yok)
    [InlineData("2026-12-04T12:00:00Z", "2026-12-04")]
    public void Today_IsTheTurkeyCalendarDay(string utc, string expected)
        => Assert.Equal(DateOnly.Parse(expected), TurkeyTime.Today(new FixedTime(DateTimeOffset.Parse(utc))));
}
