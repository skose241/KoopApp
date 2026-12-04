using KoopApp.Domain.Milk;

namespace KoopApp.Domain.Tests;

/// <summary>
/// Süt kazancı hesabı (docs/sut-ve-fiyat-kurallari.md §3). Veritabanı yok: yalnızca saf hesap.
/// Tüm tutarlar uydurmadır; örnek Excel'in "aylık toplam kg x fiyat" kuralını aynen sınar.
/// </summary>
public class MilkEarningsCalculatorTests
{
    private static readonly DateOnly Nov1 = new(2026, 11, 1);

    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static DailyMilk Day(int month, int day, decimal kg) => new(D(month, day), kg);

    private static IReadOnlyList<MilkPrice> Prices(params (DateOnly From, decimal Price)[] p)
        => p.Select(x => new MilkPrice(x.From, x.Price)).ToList();

    // ---------- Excel ile aynı sonuç ----------

    [Fact]
    public void SinglePriceAllMonth_EqualsMonthlyTotalKgTimesPrice_LikeTheSampleExcel()
    {
        // Excel: aylık toplam kg x süt birim fiyatı. Fiyat ay içinde değişmediği için sonuç birebir aynı olmalı.
        var days = Enumerable.Range(1, 30).Select(d => Day(11, d, 54.1m + d * 0.37m)).ToList();
        var totalKg = days.Sum(d => d.Kg);
        var prices = Prices((D(10, 1), 18.50m));

        var result = MilkEarningsCalculator.Monthly(Nov1, days, prices);

        Assert.Equal(totalKg, result.TotalKg);
        Assert.Equal(MilkEarningsCalculator.RoundMoney(totalKg * 18.50m), result.GrossAmount);
        var period = Assert.Single(result.Periods);
        Assert.Equal(18.50m, period.UnitPrice);
        Assert.False(result.HasUnpricedMilk);
    }

    [Fact]
    public void PriceThatStartedBeforeTheMonth_StillApplies()
    {
        var result = MilkEarningsCalculator.Monthly(Nov1, [Day(11, 5, 100m)], Prices((new DateOnly(2026, 6, 1), 16m)));

        Assert.Equal(1600m, result.GrossAmount);
    }

    // ---------- Ay ortasında fiyat değişimi ----------

    [Fact]
    public void MidMonthPriceChange_TwoPeriods_EachWithItsOwnPrice()
    {
        // 1-15 eski, 16-30 yeni fiyat (belge ornek-veri-analizi).
        var days = new[] { Day(11, 14, 100m), Day(11, 15, 100m), Day(11, 16, 100m), Day(11, 30, 50m) };
        var prices = Prices((D(10, 1), 18m), (D(11, 16), 19m));

        var result = MilkEarningsCalculator.Monthly(Nov1, days, prices);

        Assert.Equal(2, result.Periods.Count);
        Assert.Equal(200m, result.Periods[0].Kg);
        Assert.Equal(3600m, result.Periods[0].Amount);
        Assert.Equal(D(11, 14), result.Periods[0].FirstDay);
        Assert.Equal(D(11, 15), result.Periods[0].LastDay);
        Assert.Equal(150m, result.Periods[1].Kg);
        Assert.Equal(2850m, result.Periods[1].Amount);
        Assert.Equal(3600m + 2850m, result.GrossAmount);
        Assert.Equal(350m, result.TotalKg);
    }

    [Fact]
    public void PriceChangeExactlyOnTheDay_AppliesFromThatDayInclusive()
    {
        var prices = Prices((D(10, 1), 10m), (D(11, 16), 20m));

        Assert.Equal(10m, MilkEarningsCalculator.FindPrice(prices, D(11, 15))!.UnitPrice);
        Assert.Equal(20m, MilkEarningsCalculator.FindPrice(prices, D(11, 16))!.UnitPrice);
    }

    [Fact]
    public void EachPeriodIsRoundedSeparately_ThenSummed()
    {
        // 1. dönem: 3 kg x 0,3350 = 1,005 -> 1,01 ; 2. dönem: 3 kg x 0,3350 = 1,005 -> 1,01 (ayrı fiyat kayıtları, aynı değer).
        // Tek grup olsaydı 6 x 0,335 = 2,01; ayrı yuvarlamada 1,01 + 1,01 = 2,02. Belge: "her grup için ... kuruşa yuvarlanıp gruplar toplanır".
        var prices = Prices((D(10, 1), 0.3350m), (D(11, 10), 0.3350m));
        var days = new[] { Day(11, 5, 3m), Day(11, 12, 3m) };

        var result = MilkEarningsCalculator.Monthly(Nov1, days, prices);

        Assert.Equal(2, result.Periods.Count);
        Assert.Equal(2.02m, result.GrossAmount);
    }

    // ---------- İleri tarihli ve iptal edilmiş fiyat ----------

    [Fact]
    public void FuturePricedRecordsAreIgnored_UntilTheirDate()
    {
        // 1 Aralık'ta başlayacak fiyat Kasım hesabını etkilemez.
        var prices = Prices((D(10, 1), 18m), (D(12, 1), 25m));

        var result = MilkEarningsCalculator.Monthly(Nov1, [Day(11, 30, 10m)], prices);

        Assert.Equal(180m, result.GrossAmount);
        Assert.Equal(18m, Assert.Single(result.Periods).UnitPrice);
    }

    [Fact]
    public void CancelledPrice_IsNotPassedIn_SoThePreviousPriceStaysInForce()
    {
        // İptal edilen fiyat hesaba hiç verilmez (çağıran yalnızca iptal edilmemişleri okur). 16 Kasım fiyatı iptalse tüm ay eski fiyatla hesaplanır.
        var withCancelled = Prices((D(10, 1), 18m), (D(11, 16), 99m));
        var withoutCancelled = Prices((D(10, 1), 18m));
        var days = new[] { Day(11, 20, 10m) };

        Assert.Equal(990m, MilkEarningsCalculator.Monthly(Nov1, days, withCancelled).GrossAmount);
        Assert.Equal(180m, MilkEarningsCalculator.Monthly(Nov1, days, withoutCancelled).GrossAmount);
    }

    // ---------- Fiyatsız gün ----------

    [Fact]
    public void DaysBeforeTheFirstPrice_AreUnpriced_AndWarnedAbout()
    {
        var prices = Prices((D(11, 10), 20m));
        var days = new[] { Day(11, 8, 40m), Day(11, 9, 60m), Day(11, 10, 100m) };

        var result = MilkEarningsCalculator.Monthly(Nov1, days, prices);

        Assert.True(result.HasUnpricedMilk);
        Assert.Equal(100m, result.UnpricedKg);
        Assert.Equal([D(11, 8), D(11, 9)], result.UnpricedDates);
        Assert.Equal(100m, result.PricedKg);
        Assert.Equal(200m, result.TotalKg);
        Assert.Equal(2000m, result.GrossAmount); // fiyatsız günlerin sütü brüte DAHİL DEĞİL
    }

    [Fact]
    public void NoPriceAtAll_GrossIsZero_AndEverythingIsUnpriced()
    {
        var result = MilkEarningsCalculator.Monthly(Nov1, [Day(11, 1, 50m)], []);

        Assert.Equal(0m, result.GrossAmount);
        Assert.True(result.HasUnpricedMilk);
        Assert.Empty(result.Periods);
    }

    [Fact]
    public void Daily_UnpricedDay_HasNoPriceAndNoAmount()
    {
        var daily = MilkEarningsCalculator.Daily([Day(11, 8, 40m), Day(11, 10, 10m)], Prices((D(11, 10), 20m)));

        Assert.False(daily[0].HasPrice);
        Assert.Null(daily[0].Amount);
        Assert.Equal(200m, daily[1].Amount);
    }

    // ---------- Yuvarlama ----------

    [Theory]
    [InlineData(0.005, 0.01)]    // yarım değerde sıfırdan uzağa (bankacı yuvarlaması 0,00 verirdi)
    [InlineData(0.015, 0.02)]
    [InlineData(0.025, 0.03)]
    [InlineData(0.004999, 0.00)]
    [InlineData(1.005, 1.01)]
    [InlineData(2.675, 2.68)]
    [InlineData(-0.005, -0.01)]
    public void RoundMoney_IsAwayFromZero(double input, double expected)
        => Assert.Equal((decimal)expected, MilkEarningsCalculator.RoundMoney((decimal)input));

    [Fact]
    public void FractionOfAKurus_IsRoundedOnTheMonthlyPeriodNotPerDay()
    {
        // 10 gün x 0,5 kg x 18,7550 = 93,775 -> 93,78. Günlük yuvarlayıp toplasaydık 9,3775 -> 9,38 x 10 = 93,80 çıkardı.
        var days = Enumerable.Range(1, 10).Select(d => Day(11, d, 0.5m)).ToList();
        var prices = Prices((D(10, 1), 18.7550m));

        var monthly = MilkEarningsCalculator.Monthly(Nov1, days, prices);
        var dailySum = MilkEarningsCalculator.Daily(days, prices).Sum(d => d.Amount!.Value);

        Assert.Equal(93.78m, monthly.GrossAmount);
        Assert.Equal(93.80m, dailySum); // günlük bilgi amaçlıdır; resmi tutar aylıktır, birkaç kuruş fark olabilir
    }

    [Fact]
    public void SubKurusUnitPrice_IsKept_AndAmountRoundedToKurus()
    {
        var result = MilkEarningsCalculator.Monthly(Nov1, [Day(11, 3, 100m)], Prices((D(10, 1), 18.7549m)));

        Assert.Equal(1875.49m, result.GrossAmount);
    }

    // ---------- Biçim ve savunma ----------

    [Fact]
    public void EntriesOfTheSameDay_AreMerged()
    {
        var result = MilkEarningsCalculator.Monthly(Nov1, [Day(11, 3, 40m), Day(11, 3, 60m)], Prices((D(10, 1), 10m)));

        Assert.Equal(1000m, result.GrossAmount);
        Assert.Equal(100m, result.TotalKg);
    }

    [Fact]
    public void EmptyMonth_IsZero()
    {
        var result = MilkEarningsCalculator.Monthly(Nov1, [], Prices((D(10, 1), 18m)));

        Assert.Equal(0m, result.GrossAmount);
        Assert.Equal(0m, result.TotalKg);
        Assert.False(result.HasUnpricedMilk);
    }

    [Fact]
    public void DayOutsideTheMonth_Throws()
        => Assert.Throws<ArgumentException>(() => MilkEarningsCalculator.Monthly(Nov1, [Day(12, 1, 10m)], Prices((D(10, 1), 18m))));

    [Fact]
    public void NegativeKg_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(() => MilkEarningsCalculator.Monthly(Nov1, [Day(11, 1, -1m)], Prices((D(10, 1), 18m))));

    [Fact]
    public void TwoActivePricesWithTheSameStart_Throws()
        => Assert.Throws<ArgumentException>(() => MilkEarningsCalculator.Monthly(Nov1, [Day(11, 1, 1m)], Prices((D(10, 1), 18m), (D(10, 1), 19m))));

    [Fact]
    public void PriceOrderDoesNotMatter()
    {
        var days = new[] { Day(11, 3, 10m), Day(11, 20, 10m) };
        var a = MilkEarningsCalculator.Monthly(Nov1, days, Prices((D(10, 1), 10m), (D(11, 16), 20m)));
        var b = MilkEarningsCalculator.Monthly(Nov1, days, Prices((D(11, 16), 20m), (D(10, 1), 10m)));

        Assert.Equal(a.GrossAmount, b.GrossAmount);
        Assert.Equal(300m, a.GrossAmount);
    }
}
