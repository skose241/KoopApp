using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Pricing;

namespace KoopApp.Api.Infrastructure.Persistence.Demo;

public sealed record DemoPrice(string ProductCode, DateOnly EffectiveFrom, decimal UnitPrice, bool Cancelled = false);

public sealed record DemoMilkEntry(int MemberIndex, DateOnly Date, MilkShift Shift, decimal Kg);

public sealed record DemoProduct(string Code, string Name, ProductCategory Category, bool HasSupplier);

/// <summary>
/// Demo verisinin SAF (veritabanından bağımsız) tarifi: tarihler "bugün"e göre hesaplanır; tüm değerler uydurmadır ve deterministiktir.
/// Ayrı tutulmasının nedeni: fiyat/miktar üretimi (ör. son ayda ay ortası fiyat değişimi) veritabanı olmadan test edilebilsin.
/// </summary>
public static class DemoDataPlan
{
    public const int MemberCount = 5;
    public const int MinMilkDays = 45;
    public const int RandomSeed = 20261203;

    public static IReadOnlyList<DemoProduct> Products { get; } =
    [
        new("DEMO-YEM-SUT", "Demo Süt Yemi", ProductCategory.Feed, true),
        new("DEMO-YEM-BUZAGI", "Demo Buzağı Yemi", ProductCategory.Feed, true),
        new("DEMO-GUBRE", "Demo Gübre (20-20-0)", ProductCategory.Fertilizer, true),
        new("DEMO-ILAC", "Demo Tarım İlacı", ProductCategory.Medicine, true),
        new("DEMO-SU", "Demo Sulama Saati", ProductCategory.Water, false),
        new("DEMO-MAKINE", "Demo Makine Kiralama Saati", ProductCategory.Machine, false),
    ];

    /// <summary>
    /// Son 6 ay + ileri tarihli bir fiyat + iptal edilmiş bir örnek. Süt: son TAMAMLANAN ayın 16'sında fiyat değişir
    /// (o ay iki dönemli hesaplanır); gelecek ayın 1'i için ileri tarihli fiyat vardır.
    /// </summary>
    public static IReadOnlyList<DemoPrice> Prices(DateOnly today)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        DateOnly M(int offset, int day = 1) => thisMonth.AddMonths(offset).AddDays(day - 1);

        return
        [
            new(WellKnownProducts.MilkCode, M(-6), 16.8000m),
            new(WellKnownProducts.MilkCode, M(-4), 17.4000m),
            new(WellKnownProducts.MilkCode, M(-3), 18.2500m),
            new(WellKnownProducts.MilkCode, M(-1, 16), 19.0000m),
            new(WellKnownProducts.MilkCode, M(1), 19.6000m), // ileri tarihli
            new(WellKnownProducts.MilkCode, M(0), 20.5000m, Cancelled: true), // yanlış girilmiş, iptal edilmiş örnek

            new("DEMO-YEM-SUT", M(-6), 780.00m),
            new("DEMO-YEM-SUT", M(-3), 810.00m),
            new("DEMO-YEM-SUT", M(-1, 10), 845.00m),
            new("DEMO-YEM-BUZAGI", M(-5), 920.00m),
            new("DEMO-YEM-BUZAGI", M(-2), 960.00m),
            new("DEMO-GUBRE", M(-6), 650.00m),
            new("DEMO-GUBRE", M(-3), 690.00m),
            new("DEMO-GUBRE", M(-1), 735.00m),
            new("DEMO-ILAC", M(-5), 120.00m),
            new("DEMO-ILAC", M(-2, 5), 135.00m),
            new("DEMO-SU", M(-6), 45.00m),
            new("DEMO-SU", M(-4), 50.00m),
            new("DEMO-MAKINE", M(-6), 400.00m),
            new("DEMO-MAKINE", M(-2, 5), 450.00m),
        ];
    }

    /// <summary>İlk süt günü: en az <see cref="MinMilkDays"/> gün geri; ama son tamamlanan ayın tamamı (ay ortası fiyat değişimi iki dönemli görünsün) kapsanır.</summary>
    public static DateOnly MilkStart(DateOnly today)
    {
        var lastMonthStart = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var minimum = today.AddDays(-MinMilkDays);
        return lastMonthStart < minimum ? lastMonthStart : minimum;
    }

    /// <summary><see cref="MilkStart"/>'tan dünün sonuna kadar (bugün HARİÇ) sabah + akşam süt miktarları; 5 üye için hafif değişken, 15-60 kg.</summary>
    public static IReadOnlyList<DemoMilkEntry> MilkEntries(DateOnly today)
    {
        var random = new Random(RandomSeed);
        decimal[] morningBase = [32m, 46m, 24m, 54m, 38m]; // üye başına sabah ortalaması (kg)
        var entries = new List<DemoMilkEntry>();
        for (var date = MilkStart(today); date < today; date = date.AddDays(1))
        {
            for (var m = 0; m < MemberCount; m++)
            {
                foreach (var shift in new[] { MilkShift.Morning, MilkShift.Evening })
                {
                    var baseKg = shift == MilkShift.Morning ? morningBase[m] : morningBase[m] * 0.85m;
                    var jitter = (decimal)(random.NextDouble() * 0.30 - 0.15); // +-%15
                    var kg = Math.Clamp(decimal.Round(baseKg * (1 + jitter), 1), 15m, 60m);
                    entries.Add(new DemoMilkEntry(m, date, shift, kg));
                }
            }
        }

        return entries;
    }
}
