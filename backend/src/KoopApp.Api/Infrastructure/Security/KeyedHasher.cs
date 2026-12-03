using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Infrastructure.Security;

/// <summary>
/// Gizli anahtarlı (HMAC-SHA256) özet. OTP kodu, telefon ve token özetleri için kullanılır.
/// </summary>
// NEDEN düz SHA değil HMAC: 6 haneli OTP'nin (1 milyon olasılık) ya da telefon numarasının tuzsuz özeti veritabanı sızarsa
// saniyeler içinde çözülür. Anahtar yapılandırmadadır, veritabanında değil.
// Anahtar olarak NationalId:HashKey yeniden kullanılır (tek gizli anahtar yönetimi); alanlar arası karışmasın diye her özet bir
// "amaç" öneki taşır (domain separation).
public interface IKeyedHasher
{
    /// <summary>hex, küçük harf, 64 karakter.</summary>
    string Compute(string purpose, string value);

    bool Equals(string purpose, string value, string expectedHash);
}

public sealed class KeyedHasher : IKeyedHasher
{
    private readonly byte[] _key;

    public KeyedHasher(IOptions<NationalIdOptions> options)
    {
        var key = options.Value.HashKey;
        if (string.IsNullOrWhiteSpace(key) || key.Length < NationalIdProtector.MinimumHashKeyLength)
        {
            throw new InvalidOperationException($"'{NationalIdOptions.SectionName}:HashKey' tanımlı değil ya da çok kısa.");
        }

        _key = Encoding.UTF8.GetBytes(key);
    }

    public string Compute(string purpose, string value)
        => Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(purpose + ":" + value)));

    // Sabit zamanlı karşılaştırma: özetin kaç baytının tuttuğu zamanlamadan sızmasın.
    public bool Equals(string purpose, string value, string expectedHash)
        => CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Compute(purpose, value)), Encoding.ASCII.GetBytes(expectedHash));
}
