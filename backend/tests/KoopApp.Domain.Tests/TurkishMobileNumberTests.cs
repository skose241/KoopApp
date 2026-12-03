using KoopApp.Domain.Members;

namespace KoopApp.Domain.Tests;

public class TurkishMobileNumberTests
{
    // Tüm numaralar uydurmadır.
    [Theory]
    [InlineData("0532 000 00 01", "+905320000001")]
    [InlineData("05320000001", "+905320000001")]
    [InlineData("5320000001", "+905320000001")]
    [InlineData("905320000001", "+905320000001")]
    [InlineData("+905320000001", "+905320000001")]
    [InlineData("+90 (532) 000-00-01", "+905320000001")]
    [InlineData("00905320000001", "+905320000001")]
    [InlineData("  0532.000.00.01 ", "+905320000001")]
    public void ValidFormats_AreNormalizedToE164(string raw, string expected)
    {
        Assert.True(TurkishMobileNumber.TryNormalize(raw, out var result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("02120000001")]      // sabit hat
    [InlineData("053200000")]        // kısa
    [InlineData("053200000011")]     // uzun
    [InlineData("+445320000001")]    // başka ülke
    [InlineData("0532abc0001")]      // harf
    [InlineData("0532-000-00-0+1")]  // gövdede '+'
    public void InvalidInputs_AreRejected(string? raw)
    {
        Assert.False(TurkishMobileNumber.TryNormalize(raw, out var result));
        Assert.Equal(string.Empty, result);
    }
}
