using System.Security.Cryptography;
using System.Text;
using KoopApp.Domain.Members;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Infrastructure.Security;

/// <summary>
/// TC kimlik no koruması (KVKK). Açık TC yalnızca bellekte ve yalnızca bu sınıfın çağıranlarında bulunur;
/// veritabanına şifreli + arama hash'i olarak, API yanıtına ve loglara maskeli olarak girer.
/// </summary>
public interface INationalIdProtector
{
    /// <summary>Saklamak için şifreler (Data Protection). Her çağrıda farklı çıktı üretir; arama için kullanılmaz.</summary>
    string Encrypt(string nationalId);

    string Decrypt(string encrypted);

    /// <summary>Arama/benzersizlik için deterministik HMAC-SHA256 (hex, küçük harf, 64 karakter).</summary>
    string ComputeLookupHash(string nationalId);

    /// <summary>"10456789012" -> "104******12". Log ve hata mesajlarında yalnızca bu kullanılır.</summary>
    string Mask(string nationalId);
}

public sealed class NationalIdOptions
{
    public const string SectionName = "NationalId";

    /// <summary>TC arama hash'inin gizli anahtarı. Production'da ortam değişkeninden (NationalId__HashKey) verilir.</summary>
    public string HashKey { get; set; } = string.Empty;
}

public sealed class NationalIdProtector : INationalIdProtector
{
    public const int MinimumHashKeyLength = 32;

    // Amaç dizgesi (purpose): başka alanlardaki Data Protection şifrelemeleriyle karışmasın diye bu alana özeldir.
    // DEĞİŞTİRİLİRSE mevcut şifreli TC'ler çözülemez.
    private const string Purpose = "KoopApp.Member.NationalId.v1";

    private readonly IDataProtector _protector;
    private readonly byte[] _hashKey;

    public NationalIdProtector(IDataProtectionProvider provider, IOptions<NationalIdOptions> options)
    {
        var key = options.Value.HashKey;
        if (string.IsNullOrWhiteSpace(key) || key.Length < MinimumHashKeyLength)
        {
            // Anahtar değeri mesaja yazılmaz.
            throw new InvalidOperationException(
                $"'{NationalIdOptions.SectionName}:HashKey' tanımlı değil ya da {MinimumHashKeyLength} karakterden kısa. " +
                "Production'da ortam değişkeniyle verin (NationalId__HashKey); anahtar kaybolursa TC aramaları bozulur.");
        }

        _protector = provider.CreateProtector(Purpose);
        _hashKey = Encoding.UTF8.GetBytes(key);
    }

    public string Encrypt(string nationalId) => _protector.Protect(nationalId);

    public string Decrypt(string encrypted) => _protector.Unprotect(encrypted);

    // NEDEN düz SHA değil HMAC + gizli anahtar: TC uzayı küçüktür (~900 milyon olası değer, üstüne kontrol hanesi
    // algoritması bunu daha da daraltır). Tuzsuz bir hash sızarsa tüm değerler dakikalar içinde kaba kuvvetle çözülür.
    // Anahtar veritabanında değil yapılandırmada durduğundan, yalnızca veritabanı sızsa bile hash geri çevrilemez.
    public string ComputeLookupHash(string nationalId)
        => Convert.ToHexStringLower(HMACSHA256.HashData(_hashKey, Encoding.UTF8.GetBytes(nationalId)));

    public string Mask(string nationalId) => NationalIdValidator.Mask(nationalId);
}
