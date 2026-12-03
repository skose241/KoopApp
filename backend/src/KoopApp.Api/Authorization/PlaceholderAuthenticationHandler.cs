using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Authorization;

/// <summary>
/// GEÇİCİ kimlik doğrulama şeması: hiçbir isteği kimlik doğrulanmış saymaz; challenge 401, forbid 403 döner.
/// JWT + refresh token işi (sonraki iş) geldiğinde bu şema JwtBearer ile DEĞİŞTİRİLECEK.
/// Neden gerekli: yetkilendirme challenge/forbid için bir varsayılan şema ister; olmazsa 401 yerine 500 oluşur.
/// </summary>
public sealed class PlaceholderAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Placeholder";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
}
