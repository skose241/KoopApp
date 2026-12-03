using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace KoopApp.Api.Authorization;

/// <summary>İsteği yapan kullanıcı. Handler'lar HttpContext'e doğrudan bağlanmasın diye soyutlanmıştır.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Kimlik doğrulanmadıysa null.</summary>
    Guid? UserId { get; }

    Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken);
}

/// <summary>
/// "Kimin adına" bilgisi: çalışan bir çiftçi adına işlem yaptığında handler SetOnBehalfOf çağırır;
/// audit interceptor bu değeri OnBehalfOfUserId olarak kaydeder. İstek (scope) başına bir örnek vardır.
/// </summary>
// Bu sınıf yalnızca bilgi taşır; "bu kişi gerçekten o adına işlem yapabilir mi" kararı handler'ın işidir
// (ör. Requests.Records.Create.OnBehalf iznini ICurrentUser ile kontrol ederek).
public interface IActingOnBehalfOf
{
    Guid? UserId { get; }

    void SetOnBehalfOf(Guid userId);
}

public sealed class ActingOnBehalfOf : IActingOnBehalfOf
{
    public Guid? UserId { get; private set; }

    public void SetOnBehalfOf(Guid userId) => UserId = userId;
}

public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor, IServiceProvider services) : ICurrentUser
{
    public bool IsAuthenticated => UserId is not null;

    // Kimlik JWT'nin sub claim'inden okunur. İzinler token'a gömülmez, DB'den çözülür (izin değişikliği hemen etkili olsun).
    public Guid? UserId => TryGetUserId(httpContextAccessor.HttpContext?.User);

    public static Guid? TryGetUserId(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        // JWT'de kimlik "sub" claim'idir (MapInboundClaims kapalı, bkz. Program.cs); test şeması ise NameIdentifier üretir. İkisi de kabul.
        var value = principal.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out var id) ? id : null;
    }

    public async Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken)
    {
        if (UserId is not { } id)
        {
            return false;
        }

        // IPermissionService DbContext'e, DbContext audit interceptor'a, o da ICurrentUser'a bağlıdır; döngüyü kırmak için tembel çözülür.
        return await services.GetRequiredService<IPermissionService>().HasPermissionAsync(id, permission, cancellationToken);
    }
}
