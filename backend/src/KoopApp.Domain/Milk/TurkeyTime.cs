namespace KoopApp.Domain.Milk;

/// <summary>
/// Türkiye saati (Europe/Istanbul) ile "bugün" hesabı. Süt kaydının tarihi ve "aynı gün içinde düzeltme" kuralı Türkiye gününe göre işler.
/// </summary>
// Neden ayrı sınıf: sunucu saati UTC'dir; gece 21:00-24:00 UTC arası Türkiye'de zaten ertesi gündür. "Bugün"ü UTC'den almak
// akşam vardiyasını yanlış güne yazdırırdı. Saat kaynağı TimeProvider'dır; testler sahte saat verebilir.
public static class TurkeyTime
{
    private static readonly TimeZoneInfo Zone = Resolve();

    /// <summary>Verilen anın Türkiye'deki takvim günü.</summary>
    public static DateOnly DateOf(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>UTC olarak saklanan zamanın (Kind belirsiz olabilir) Türkiye'deki takvim günü.</summary>
    public static DateOnly DateOfUtc(DateTime utc) => DateOf(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    public static DateOnly Today(TimeProvider time) => DateOf(time.GetUtcNow());

    private static TimeZoneInfo Resolve()
    {
        // Linux'ta IANA adı, eski Windows'ta Windows adı geçerlidir; tzdata hiç yoksa (ince konteyner) sabit +03:00 kullanılır:
        // Türkiye 2016'dan beri yaz/kış saati uygulamıyor, yani sabit +03 şu an doğrudur.
        foreach (var id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("Turkey", TimeSpan.FromHours(3), "Turkey", "Turkey");
    }
}
