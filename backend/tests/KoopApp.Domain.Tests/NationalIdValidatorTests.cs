using KoopApp.Api.TestSupport;
using KoopApp.Domain.Members;

namespace KoopApp.Domain.Tests;

public class NationalIdValidatorTests
{
    [Fact]
    public void GeneratedNumbers_AreValid()
    {
        for (var i = 0; i < 200; i++)
        {
            var id = FakeNationalId.Create();
            Assert.Equal(NationalIdCheck.Valid, NationalIdValidator.Check(id));
        }
    }

    [Fact]
    public void KnownAlgorithmExample_IsValid()
    {
        // İlk 9 hane 123456782 -> 10. hane: ((1+3+5+7+2)*7 - (2+4+6+8)) = 126-20 = 106 -> 6; 11. hane: (18+20+6) = 44 -> 4.
        // (Elle hesaplanmış, uydurma bir örnek; gerçek kişiye ait değildir.)
        Assert.Equal("12345678264", FakeNationalId.WithCheckDigits("123456782"));
        Assert.Equal(NationalIdCheck.Valid, NationalIdValidator.Check("12345678264"));
    }

    [Fact]
    public void BrokenChecksum_IsInvalidChecksum()
    {
        var valid = FakeNationalId.Create();
        Assert.Equal(NationalIdCheck.InvalidChecksum, NationalIdValidator.Check(FakeNationalId.WithBrokenChecksum(valid)));
    }

    [Fact]
    public void BrokenTenthDigit_IsInvalidChecksum()
    {
        var valid = FakeNationalId.Create();
        var tenth = ((valid[9] - '0') + 1) % 10;
        Assert.Equal(NationalIdCheck.InvalidChecksum, NationalIdValidator.Check(valid[..9] + tenth + valid[10]));
    }

    [Theory]
    [InlineData(null, NationalIdCheck.InvalidLength)]
    [InlineData("", NationalIdCheck.InvalidLength)]
    [InlineData("1234567890", NationalIdCheck.InvalidLength)]
    [InlineData("123456789012", NationalIdCheck.InvalidLength)]
    [InlineData("1234567890a", NationalIdCheck.NonDigit)]
    [InlineData("12345 78264", NationalIdCheck.NonDigit)]
    [InlineData("02345678264", NationalIdCheck.LeadingZero)]
    public void FormatErrors_AreReportedSeparately(string? value, NationalIdCheck expected)
        => Assert.Equal(expected, NationalIdValidator.Check(value));

    [Fact]
    public void Mask_ShowsFirstThreeAndLastTwoDigits()
    {
        Assert.Equal("123******64", NationalIdValidator.Mask("12345678264"));
        Assert.Equal("***", NationalIdValidator.Mask("123"));
    }
}
