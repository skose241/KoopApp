using System.Security.Cryptography;

namespace KoopApp.Api.Features.Auth;

public enum RefreshTokenState
{
    /// <summary>Kullanılabilir.</summary>
    Usable,

    Expired,

    /// <summary>Daha önce kullanıldı (döndürüldü) ya da iptal edildi: yeniden gelmesi çalınma belirtisidir.</summary>
    Reused,
}

/// <summary>
/// Refresh token kaydı. Düz token saklanmaz, yalnızca SHA-256 özeti saklanır.
/// Aynı oturumun (giriş) ardışık token'ları aynı <see cref="FamilyId"/>'yi taşır.
/// </summary>
// NEDEN yalnızca SHA-256 (HMAC değil): token 256 bit kriptografik rastgeledir; kaba kuvvetle tahmin edilemez, tuz/anahtar gerekmez.
public class RefreshToken
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid UserId { get; init; }

    /// <summary>Oturum ailesi: rotasyonla üretilen tüm token'lar aynı aileyi paylaşır; çalınma tespitinde aile bütün olarak iptal edilir.</summary>
    public Guid FamilyId { get; init; }

    public string TokenHash { get; init; } = string.Empty;

    public DateTime CreatedAtUtc { get; init; }

    public DateTime ExpiresAtUtc { get; init; }

    /// <summary>Ailenin mutlak bitişi (ilk girişten + 90 gün). Rotasyonla üretilen token'lar bunu aşamaz; çalınmış bir token zinciri sonsuza dek yaşatılamaz.</summary>
    public DateTime FamilyExpiresAtUtc { get; init; }

    /// <summary>Rotasyonla kullanıldı (yenisi üretildi).</summary>
    public DateTime? UsedAtUtc { get; set; }

    public DateTime? RevokedAtUtc { get; set; }

    public static string GenerateToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(global::System.Text.Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// Saf karar: kullanılmış/iptal edilmiş token'ın yeniden gelmesi (Reused) süre dolumundan ÖNCE sayılır;
    /// çünkü süresi dolmuş bile olsa kullanılmış bir token'ın sunulması çalınma işareti olabilir.
    /// </summary>
    public RefreshTokenState Evaluate(DateTime nowUtc)
    {
        if (UsedAtUtc is not null || RevokedAtUtc is not null)
        {
            return RefreshTokenState.Reused;
        }

        return nowUtc >= ExpiresAtUtc ? RefreshTokenState.Expired : RefreshTokenState.Usable;
    }

    internal static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
