namespace KoopApp.Api.TestSupport;

/// <summary>
/// Test için SAHTE ama algoritmaya uyan TC kimlik numaraları üretir. Gerçek kişilere ait hiçbir değer içermez:
/// ilk 9 hane rastgele seçilir, 10. ve 11. hane kontrol algoritmasıyla hesaplanır.
/// </summary>
public static class FakeNationalId
{
    private static readonly Random Rng = new();
    private static readonly object Gate = new();

    /// <summary>Rastgele, geçerli (kontrol haneleri doğru) bir numara.</summary>
    public static string Create()
    {
        lock (Gate)
        {
            var first9 = Rng.Next(1, 10).ToString() + Rng.Next(0, 100_000_000).ToString("D8");
            return WithCheckDigits(first9);
        }
    }

    /// <summary>İlk 9 haneden kontrol hanelerini hesaplayıp 11 haneli numarayı döndürür.</summary>
    public static string WithCheckDigits(string first9)
    {
        var d = first9.Select(c => c - '0').ToArray();
        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        var tenth = (((odd * 7) - even) % 10 + 10) % 10;
        var eleventh = (odd + even + tenth) % 10;
        return first9 + tenth + eleventh;
    }

    /// <summary>Geçerli bir numaranın 11. hanesini bozar: biçim doğru, kontrol hanesi yanlış.</summary>
    public static string WithBrokenChecksum(string valid)
        => valid[..10] + (((valid[10] - '0') + 1) % 10);

    /// <summary>Rastgele, geçerli biçimde bir Türkiye cep numarası (05xxxxxxxxx).</summary>
    public static string CreatePhone()
    {
        lock (Gate)
        {
            return "05" + Rng.Next(0, 1_000_000_000).ToString("D9");
        }
    }
}
