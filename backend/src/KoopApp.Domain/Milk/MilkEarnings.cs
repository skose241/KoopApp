namespace KoopApp.Domain.Milk;

/// <summary>Bir süt fiyatı: bu tarihten itibaren (bir sonraki fiyatın başlangıcına kadar) geçerli. İptal edilmiş fiyatlar buraya HİÇ verilmez.</summary>
public sealed record MilkPrice(DateOnly EffectiveFrom, decimal UnitPrice);

/// <summary>Bir günün toplam süt miktarı (iki vardiya toplamı).</summary>
public sealed record DailyMilk(DateOnly Date, decimal Kg);

/// <param name="UnitPrice">O günün fiyatı; tanımlı fiyat yoksa null ("fiyat tanımlı değil").</param>
/// <param name="Amount">Bilgi amaçlı günlük tutar (kuruşa yuvarlı); fiyat yoksa null.</param>
public sealed record DailyEarning(DateOnly Date, decimal Kg, decimal? UnitPrice, decimal? Amount)
{
    public bool HasPrice => UnitPrice is not null;
}

/// <summary>Aylık hesabın bir fiyat dönemi dilimi: aynı fiyat kaydı altında kalan günlerin toplamı.</summary>
public sealed record PricePeriodEarning(
    DateOnly PriceEffectiveFrom, decimal UnitPrice, decimal Kg, decimal Amount, DateOnly FirstDay, DateOnly LastDay);

public sealed record MonthlyEarning(
    decimal TotalKg,
    decimal PricedKg,
    decimal UnpricedKg,
    decimal GrossAmount,
    IReadOnlyList<PricePeriodEarning> Periods,
    IReadOnlyList<DateOnly> UnpricedDates)
{
    /// <summary>Fiyatı tanımlı olmayan günlerde süt var: aylık özet bunu uyarı olarak göstermeli; brüt tutar bu kg'ları içermez.</summary>
    public bool HasUnpricedMilk => UnpricedKg > 0;
}

/// <summary>
/// Süt kazancı hesabı (docs/sut-ve-fiyat-kurallari.md §3). SAF sınıf: veritabanı/saat bilmez, girdisi verilen fiyat ve miktarlardır.
/// </summary>
// Neden saf: çiftçinin parası bu hesaba bağlı (Faz 3 hakedişi de bunu kullanır). Veritabanı olmadan, hızlı ve yoğun test edilebilsin diye.
// Kural özeti: her gün KENDİ tarihindeki geçerli fiyatla değerlenir; aylık brüt = fiyat dönemlerine göre gruplanmış (kg x fiyat) tutarlarının
// HER BİRİ kuruşa yuvarlanıp toplanması. Günlük tutar yalnızca bilgidir; günlüklerin toplamı aylıktan birkaç kuruş farklı olabilir.
public static class MilkEarningsCalculator
{
    /// <summary>Para yuvarlama: kuruşa, yarım değerde sıfırdan uzağa.</summary>
    public static decimal RoundMoney(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>Tarihte geçerli fiyat: başlangıcı tarihten önce/aynı olanların en yenisi; hiçbiri yoksa null.</summary>
    public static MilkPrice? FindPrice(IReadOnlyList<MilkPrice> prices, DateOnly date)
    {
        MilkPrice? found = null;
        foreach (var price in prices)
        {
            if (price.EffectiveFrom <= date && (found is null || price.EffectiveFrom > found.EffectiveFrom))
            {
                found = price;
            }
        }

        return found;
    }

    /// <summary>Günlük (bilgi amaçlı) kazançlar. Aynı tarihli girdiler birleştirilir; sonuç tarihe göre sıralıdır.</summary>
    public static IReadOnlyList<DailyEarning> Daily(IEnumerable<DailyMilk> days, IReadOnlyList<MilkPrice> prices)
    {
        ValidatePrices(prices);
        return Merge(days)
            .Select(d =>
            {
                var price = FindPrice(prices, d.Date);
                return new DailyEarning(d.Date, d.Kg, price?.UnitPrice, price is null ? null : RoundMoney(d.Kg * price.UnitPrice));
            })
            .ToList();
    }

    /// <summary>
    /// Aylık brüt kazanç. <paramref name="days"/> yalnızca <paramref name="month"/> ayının günlerini içermelidir
    /// (başka aydan gün gelirse hata: ay sınırını yanlış kesen bir çağrı sessizce yanlış toplam üretmesin).
    /// </summary>
    public static MonthlyEarning Monthly(DateOnly month, IEnumerable<DailyMilk> days, IReadOnlyList<MilkPrice> prices)
    {
        ValidatePrices(prices);
        var merged = Merge(days).ToList();
        foreach (var d in merged)
        {
            if (d.Date.Year != month.Year || d.Date.Month != month.Month)
            {
                throw new ArgumentException($"{d.Date:yyyy-MM-dd} günü {month:yyyy-MM} ayına ait değil.", nameof(days));
            }
        }

        var periods = new List<PricePeriodEarning>();
        var unpricedDates = new List<DateOnly>();
        decimal unpricedKg = 0;

        // Fiyat dönemine (fiyat kaydına) göre grupla: aynı değerli iki ayrı kayıt ayrı gruptur; belge "fiyat dönemlerine göre" der.
        foreach (var group in merged.GroupBy(d => FindPrice(prices, d.Date)?.EffectiveFrom).OrderBy(g => g.Key))
        {
            if (group.Key is null)
            {
                unpricedKg += group.Sum(d => d.Kg);
                unpricedDates.AddRange(group.Select(d => d.Date).Order());
                continue;
            }

            var price = prices.Single(p => p.EffectiveFrom == group.Key.Value);
            var kg = group.Sum(d => d.Kg);
            periods.Add(new PricePeriodEarning(
                price.EffectiveFrom, price.UnitPrice, kg, RoundMoney(kg * price.UnitPrice),
                group.Min(d => d.Date), group.Max(d => d.Date)));
        }

        var pricedKg = periods.Sum(p => p.Kg);
        return new MonthlyEarning(pricedKg + unpricedKg, pricedKg, unpricedKg, periods.Sum(p => p.Amount), periods, unpricedDates);
    }

    private static IEnumerable<DailyMilk> Merge(IEnumerable<DailyMilk> days)
    {
        foreach (var d in days)
        {
            if (d.Kg < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(days), "Süt miktarı negatif olamaz.");
            }
        }

        return days.GroupBy(d => d.Date).OrderBy(g => g.Key).Select(g => new DailyMilk(g.Key, g.Sum(d => d.Kg)));
    }

    private static void ValidatePrices(IReadOnlyList<MilkPrice> prices)
    {
        // Aynı başlangıçlı iki geçerli fiyat veritabanı indeksiyle engellenir; burada da savunma: belirsiz hesap yapılmaz.
        if (prices.GroupBy(p => p.EffectiveFrom).Any(g => g.Count() > 1))
        {
            throw new ArgumentException("Aynı başlangıç tarihli birden fazla geçerli fiyat var.", nameof(prices));
        }

        if (prices.Any(p => p.UnitPrice < 0))
        {
            throw new ArgumentException("Birim fiyat negatif olamaz.", nameof(prices));
        }
    }
}
