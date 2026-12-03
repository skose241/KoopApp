using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.TestSupport;

namespace KoopApp.Api.Tests;

public class MemberImportRowValidatorTests
{
    private static RawMemberRow Raw(
        string? code = "CFT-001", string? nationalId = null, string? name = "Deneme Kişi", string? phone = "05320000001",
        string? neighborhood = "Merkez", string? balance = "0")
        => new(5, code ?? "", nationalId ?? FakeNationalId.Create(), name ?? "", phone ?? "", neighborhood ?? "", balance ?? "");

    private static RowValidation Validate(RawMemberRow raw, bool checksum = true) => MemberImportRowValidator.Validate(raw, checksum);

    [Fact]
    public void ValidRow_IsNormalized()
    {
        var id = FakeNationalId.Create();

        var result = Validate(Raw(code: " cft-007 ", nationalId: id, phone: "532 000 00 01", balance: "1250,5"));

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        var row = result.Row!;
        Assert.Equal("CFT-007", row.Code);
        Assert.Equal("+905320000001", row.PhoneE164);
        Assert.Equal(1250.5m, row.Balance);
    }

    [Theory]
    [InlineData("", "boş")]
    [InlineData("CFT001", "biçimi")]
    [InlineData("1-001", "biçimi")]
    [InlineData("CFT-", "biçimi")]
    public void BadMemberCode_IsError(string code, string expectedFragment)
    {
        var result = Validate(Raw(code: code));

        Assert.Null(result.Row);
        Assert.Contains(result.Errors, e => e.Contains("Üye kodu") && e.Contains(expectedFragment));
    }

    [Theory]
    [InlineData("12345", "11 haneli")]
    [InlineData("1234567890a", "rakam")]
    [InlineData("02345678264", "0 ile")]
    public void NationalIdFormatErrors_AreAlwaysErrors_EvenWhenChecksumDisabled(string id, string expectedFragment)
    {
        foreach (var checksum in new[] { true, false })
        {
            var result = Validate(Raw(nationalId: id), checksum);

            Assert.Null(result.Row);
            Assert.Contains(result.Errors, e => e.Contains(expectedFragment));
            Assert.DoesNotContain(result.Errors, e => e.Contains(id)); // açık TC mesaja girmez
        }
    }

    [Fact]
    public void BadChecksum_IsError_WhenFlagOn_AndWarning_WhenFlagOff()
    {
        var broken = FakeNationalId.WithBrokenChecksum(FakeNationalId.Create());

        var strict = Validate(Raw(nationalId: broken), checksum: true);
        var lenient = Validate(Raw(nationalId: broken), checksum: false);

        Assert.Null(strict.Row);
        Assert.Contains(strict.Errors, e => e.Contains("kontrol hanesi"));

        Assert.NotNull(lenient.Row);
        Assert.Empty(lenient.Errors);
        var warning = Assert.Single(lenient.Warnings);
        Assert.Contains("kontrol hanesi", warning);
        Assert.DoesNotContain(broken, warning); // yalnızca maskeli
        Assert.Contains(broken[..3] + "******" + broken[9..], warning);
    }

    [Fact]
    public void EmptyName_IsError()
        => Assert.Contains(Validate(Raw(name: "   ")).Errors, e => e.Contains("Ad soyad boş"));

    [Theory]
    [InlineData("02120000001")]
    [InlineData("abc")]
    [InlineData("0532")]
    [InlineData("")]
    public void BadPhone_IsError(string phone)
        => Assert.Contains(Validate(Raw(phone: phone)).Errors, e => e.Contains("Cep telefonu"));

    [Theory]
    [InlineData("", 0)]
    [InlineData("0", 0)]
    [InlineData("1500", 1500)]
    [InlineData("1500,75", 1500.75)]
    [InlineData("1500.75", 1500.75)]
    [InlineData("1500 ₺", 1500)]
    public void ValidBalances_AreParsed(string text, double expected)
    {
        var result = Validate(Raw(balance: text));

        Assert.Empty(result.Errors);
        Assert.Equal((decimal)expected, result.Row!.Balance);
    }

    [Theory]
    [InlineData("-5", "negatif")]
    [InlineData("abc", "sayı")]
    [InlineData("1.234,56", "sayı")]   // binlik ayırıcı tahmin edilmez
    [InlineData("12,345", "ondalık")]  // 3 ondalık
    public void BadBalances_AreErrors(string text, string expectedFragment)
        => Assert.Contains(Validate(Raw(balance: text)).Errors, e => e.Contains(expectedFragment));

    [Fact]
    public void MultipleProblems_AreAllReported()
    {
        var result = Validate(Raw(code: "", nationalId: "123", name: "", phone: "x", balance: "-1"));

        Assert.Equal(5, result.Errors.Count);
    }
}
