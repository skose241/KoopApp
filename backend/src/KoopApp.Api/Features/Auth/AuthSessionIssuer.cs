using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Features.Auth;

public interface IAuthSessionIssuer
{
    /// <summary>
    /// Kullanıcı için access token + yeni refresh token üretir. Refresh token satırı DbContext'e EKLENİR; kaydetmek çağıranın işidir
    /// (diğer değişikliklerle aynı transaction'da yazılsın diye). familyId verilmezse yeni bir oturum ailesi başlar.
    /// </summary>
    AuthSessionResponse Issue(ApplicationUser user, Guid? familyId = null);
}

public sealed class AuthSessionIssuer(
    KoopAppDbContext db, IAccessTokenService accessTokens, IOptions<JwtOptions> options, TimeProvider time) : IAuthSessionIssuer
{
    public AuthSessionResponse Issue(ApplicationUser user, Guid? familyId = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var refreshExpires = now.AddDays(options.Value.RefreshTokenDays);
        var refreshToken = RefreshToken.GenerateToken();

        db.Add(new RefreshToken
        {
            UserId = user.Id,
            FamilyId = familyId ?? Guid.CreateVersion7(),
            TokenHash = RefreshToken.Hash(refreshToken),
            CreatedAtUtc = now,
            ExpiresAtUtc = refreshExpires,
        });

        var (access, accessExpires) = accessTokens.Create(user.Id);
        return new AuthSessionResponse("Bearer", access, accessExpires, refreshToken, refreshExpires, new AuthUserInfo(user.Id, user.FullName));
    }
}
