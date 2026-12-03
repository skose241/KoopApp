using KoopApp.Api.Features.Auth;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Tests;

public class PasswordPolicyTests
{
    // Sahte kimlik bilgileri (gerçek kişiye ait değil).
    private const string Tc = "10000000078";
    private const string Phone = "+905550000001";

    [Theory]
    [InlineData("739518")]
    [InlineData("482916")]
    [InlineData("905173")]
    public void Accepts_NormalSixDigitPins(string pin)
        => Assert.Empty(PasswordPolicy.Validate(pin, Tc, Phone));

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("73951a")]
    [InlineData("abcdef")]
    [InlineData("73 518")]
    public void Rejects_WrongFormat(string pin)
        => Assert.NotEmpty(PasswordPolicy.Validate(pin, Tc, Phone));

    [Theory]
    [InlineData("111111")]
    [InlineData("000000")]
    [InlineData("123456")]
    [InlineData("234567")]
    [InlineData("654321")]
    [InlineData("012345")]
    [InlineData("543210")]
    [InlineData("121212")]
    [InlineData("123123")]
    [InlineData("112233")]
    [InlineData("454545")]
    [InlineData("198503")]
    [InlineData("190001")]
    [InlineData("209912")]
    [InlineData("200105")]
    public void Rejects_EasyPins(string pin)
        => Assert.NotEmpty(PasswordPolicy.Validate(pin, Tc, Phone));

    [Theory]
    [InlineData("189912")] // 1900'den önce: doğum yılı kuralına girmez
    [InlineData("210001")] // 2099'dan sonra
    public void BirthYearRule_OnlyCoversFirstFourDigitsBetween1900And2099(string pin)
        => Assert.Empty(PasswordPolicy.Validate(pin, null, null));

    [Fact]
    public void Rejects_AnySixConsecutiveDigitsOfNationalId()
    {
        for (var i = 0; i + 6 <= Tc.Length; i++)
        {
            var window = Tc.Substring(i, 6);
            var errors = PasswordPolicy.Validate(window, Tc, null);
            Assert.Contains(errors, e => e.Contains("TC", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Rejects_AnySixConsecutiveDigitsOfPhone_InAnyWriting()
    {
        // Telefon +90 5550000001 -> rakamlar 905550000001; 6'lı pencereler (önek dahil)
        const string digits = "905550000001";
        for (var i = 0; i + 6 <= digits.Length; i++)
        {
            Assert.Contains(PasswordPolicy.Validate(digits.Substring(i, 6), null, Phone), e => e.Contains("telefon", StringComparison.Ordinal));
        }

        Assert.Contains(PasswordPolicy.Validate("555000", null, "0555 000 00 01"), e => e.Contains("telefon", StringComparison.Ordinal));
    }

    [Fact]
    public void Messages_AreTurkish_AndNeverEchoTheSecrets()
    {
        var errors = PasswordPolicy.Validate("100000", Tc, Phone);
        Assert.All(errors, e =>
        {
            Assert.DoesNotContain(Tc, e);
            Assert.DoesNotContain("100000", e);
        });
    }
}

public class OtpChallengeTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

    private static IKeyedHasher Hasher() => new KeyedHasher(Options.Create(new NationalIdOptions { HashKey = "birim-test-icin-anahtar-0123456789abcdef-0123" }));

    private static OtpChallenge Create(IKeyedHasher hasher, string code, Guid? userId = null)
    {
        var id = Guid.NewGuid();
        return new OtpChallenge
        {
            Id = id,
            UserId = userId ?? Guid.NewGuid(),
            CodeHash = OtpChallenge.HashCode(hasher, id, code),
            CreatedAtUtc = Now,
            ExpiresAtUtc = Now + AuthPolicy.OtpLifetime,
        };
    }

    [Fact]
    public void GenerateCode_IsSixDigits_AndVaries()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => OtpChallenge.GenerateCode()).ToList();
        Assert.All(codes, c =>
        {
            Assert.Equal(6, c.Length);
            Assert.All(c, ch => Assert.True(char.IsAsciiDigit(ch)));
        });
        Assert.True(codes.Distinct().Count() > 100); // sabit/az çeşitli üretim olmadığını doğrular
    }

    [Fact]
    public void CodeHash_DoesNotContainCode_AndDependsOnChallengeId()
    {
        var h = Hasher();
        var id = Guid.NewGuid();
        var hash = OtpChallenge.HashCode(h, id, "123456");
        Assert.DoesNotContain("123456", hash);
        Assert.NotEqual(hash, OtpChallenge.HashCode(h, Guid.NewGuid(), "123456"));
    }

    [Fact]
    public void Check_IsPure_AndDistinguishesOutcomes()
    {
        var h = Hasher();
        var c = Create(h, "482916");

        Assert.Equal(OtpVerificationOutcome.Verified, c.Check("482916", Now.AddMinutes(1), h));
        Assert.Equal(OtpVerificationOutcome.WrongCode, c.Check("000000", Now.AddMinutes(1), h));
        // Saf: çağrılar durumu değiştirmez (sayaç/tüketim veritabanında atomik tutulur).
        Assert.Equal(0, c.FailedAttempts);
        Assert.Null(c.ConsumedAtUtc);
    }

    [Fact]
    public void ConsumedCode_IsRejected_AsUsedOrExhausted()
    {
        var h = Hasher();
        var used = Create(h, "482916");
        used.ConsumedAtUtc = Now;
        Assert.Equal(OtpVerificationOutcome.AlreadyUsed, used.Check("482916", Now.AddMinutes(1), h));

        var exhausted = Create(h, "482916");
        exhausted.ConsumedAtUtc = Now;
        exhausted.FailedAttempts = AuthPolicy.MaxOtpAttempts;
        Assert.Equal(OtpVerificationOutcome.AttemptsExhausted, exhausted.Check("482916", Now.AddMinutes(1), h)); // doğru kod bile geçmez
    }

    [Fact]
    public void Expires_AtFiveMinutes()
    {
        var h = Hasher();
        Assert.Equal(OtpVerificationOutcome.Verified, Create(h, "482916").Check("482916", Now.AddMinutes(5).AddTicks(-1), h));
        Assert.Equal(OtpVerificationOutcome.Expired, Create(h, "482916").Check("482916", Now.AddMinutes(5), h));
    }

    [Fact]
    public void ChallengeWithoutUser_NeverVerifies()
    {
        var h = Hasher();
        var c = Create(h, "482916");
        var noUser = new OtpChallenge { Id = c.Id, UserId = null, CodeHash = c.CodeHash, ExpiresAtUtc = Now.AddMinutes(5) };
        Assert.Equal(OtpVerificationOutcome.NoUser, noUser.Check("482916", Now, h));
    }

    [Fact]
    public void SetupToken_IsUsableOnlyBeforeExpiry_AndOnce()
    {
        var c = new OtpChallenge { SetupTokenHash = "x", SetupTokenExpiresAtUtc = Now.AddMinutes(10) };
        Assert.True(c.IsSetupTokenUsable(Now.AddMinutes(9)));
        Assert.False(c.IsSetupTokenUsable(Now.AddMinutes(10)));
        c.SetupTokenUsedAtUtc = Now;
        Assert.False(c.IsSetupTokenUsable(Now.AddMinutes(1)));
    }
}

public class RefreshTokenTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

    private static RefreshToken Token() => new() { CreatedAtUtc = Now, ExpiresAtUtc = Now.AddDays(30) };

    [Fact]
    public void FreshToken_IsUsable_UntilExpiry()
    {
        Assert.Equal(RefreshTokenState.Usable, Token().Evaluate(Now.AddDays(29)));
        Assert.Equal(RefreshTokenState.Expired, Token().Evaluate(Now.AddDays(30)));
    }

    [Fact]
    public void UsedOrRevokedToken_IsReported_AsReuse_EvenIfExpired()
    {
        var used = Token();
        used.UsedAtUtc = Now.AddMinutes(1);
        Assert.Equal(RefreshTokenState.Reused, used.Evaluate(Now.AddMinutes(2)));
        Assert.Equal(RefreshTokenState.Reused, used.Evaluate(Now.AddDays(60)));

        var revoked = Token();
        revoked.RevokedAtUtc = Now;
        Assert.Equal(RefreshTokenState.Reused, revoked.Evaluate(Now.AddMinutes(1)));
    }

    [Fact]
    public void GeneratedTokens_AreUnique_UrlSafe_AndHashedDeterministically()
    {
        var a = RefreshToken.GenerateToken();
        var b = RefreshToken.GenerateToken();
        Assert.NotEqual(a, b);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a); // 32 bayt -> 43 karakter base64url
        Assert.Equal(RefreshToken.Hash(a), RefreshToken.Hash(a));
        Assert.NotEqual(a, RefreshToken.Hash(a));
        Assert.Equal(64, RefreshToken.Hash(a).Length);
    }
}
