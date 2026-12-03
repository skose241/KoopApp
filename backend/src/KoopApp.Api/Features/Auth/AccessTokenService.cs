using System.Security.Claims;
using System.Text;
using KoopApp.Api.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace KoopApp.Api.Features.Auth;

public interface IAccessTokenService
{
    (string Token, DateTime ExpiresAtUtc) Create(Guid userId);
}

/// <summary>
/// Kısa ömürlü (varsayılan 15 dk) JWT üretir. Yalnızca kullanıcı kimliği (sub) ve jti taşır.
/// </summary>
// KARAR: İzinler/roller token'a GÖMÜLMEZ. Neden: token ömrü boyunca eski kalır; Admin bir rolün iznini değiştirdiğinde ya da bir
// kullanıcıyı pasifleştirdiğinde değişiklik hemen etkili olmalı. İzinler her istekte IPermissionService'ten (1 dk önbellek, değişimde
// anında temizlenir) çözülür. Token küçük kalır ve ele geçirilse bile içinde izin/kişisel veri bulunmaz.
public sealed class AccessTokenService(IOptions<JwtOptions> options, TimeProvider time) : IAccessTokenService
{
    public (string Token, DateTime ExpiresAtUtc) Create(Guid userId)
    {
        var jwt = options.Value;
        var now = time.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(jwt.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ]),
            NotBefore = now,
            IssuedAt = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)), SecurityAlgorithms.HmacSha256),
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}

/// <summary>JwtBearer doğrulama ayarlarını (imza anahtarı, süre) yapılandırmadan kurar.</summary>
public static class JwtBearerSetup
{
    public static void Configure(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions options, JwtOptions jwt, TimeProvider time)
    {
        // "sub" claim'i olduğu gibi kalsın (NameIdentifier'a çevrilmesin); CurrentUser sub'ı okur.
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256], // algoritma karışıklığı saldırılarına karşı yalnızca beklenen algoritma
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30), // varsayılan 5 dk, 15 dk'lık token için fazla
            // Süre denetimi TimeProvider ile yapılır (testlerde sahte saat); varsayılan doğrulayıcı sistem saatine bağlıdır.
            LifetimeValidator = (notBefore, expires, _, parameters) =>
            {
                var now = time.GetUtcNow().UtcDateTime;
                var skew = parameters.ClockSkew;
                return (notBefore is null || notBefore.Value <= now + skew) && expires is not null && expires.Value + skew > now;
            },
        };
    }
}
