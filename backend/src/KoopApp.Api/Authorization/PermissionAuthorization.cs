using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Authorization;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>Verilen izinlerden EN AZ BİRİNE sahip olmayı ister (ör. vardiya tablosu: Çalışan "kayıt girme" ya da Muhasebe "her kaydı düzenleme").</summary>
public sealed class AnyPermissionRequirement(IReadOnlyList<string> permissions) : IAuthorizationRequirement
{
    public IReadOnlyList<string> Permissions { get; } = permissions;
}

/// <summary>
/// İzin varsa geçer. İzin yoksa Fail çağırmaz, sonuçsuz bırakır: kimlik doğrulanmamışsa 401, doğrulanmış ama yetkisizse 403 döner
/// (karar framework'ün: RequireAuthenticatedUser şartı kimliksizi eler).
/// </summary>
public sealed class PermissionAuthorizationHandler(IPermissionService permissionService)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var userId = CurrentUser.TryGetUserId(context.User);
        if (userId is null)
        {
            return;
        }

        if (await permissionService.HasPermissionAsync(userId.Value, requirement.Permission, CancellationToken.None))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>Birden çok izinden biri yeterliyse geçer; yoksa sonuçsuz bırakır (401/403 ayrımı PermissionAuthorizationHandler ile aynı).</summary>
public sealed class AnyPermissionAuthorizationHandler(IPermissionService permissionService)
    : AuthorizationHandler<AnyPermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AnyPermissionRequirement requirement)
    {
        var userId = CurrentUser.TryGetUserId(context.User);
        if (userId is null)
        {
            return;
        }

        foreach (var permission in requirement.Permissions)
        {
            if (await permissionService.HasPermissionAsync(userId.Value, permission, CancellationToken.None))
            {
                context.Succeed(requirement);
                return;
            }
        }
    }
}

/// <summary>
/// "Permission:{izin}" adlı politikaları isteğe göre üretir; her izin için ayrı politika kaydı yazmak gerekmez.
/// Yeni izin eklemek = kataloğa eklemek yeterlidir.
/// </summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string PolicyPrefix = "Permission:";
    public const string AnyPolicyPrefix = "AnyPermission:";

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(AnyPolicyPrefix, StringComparison.Ordinal))
        {
            var permissions = policyName[AnyPolicyPrefix.Length..].Split('|');
            return new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new AnyPermissionRequirement(permissions))
                .Build();
        }

        if (!policyName.StartsWith(PolicyPrefix, StringComparison.Ordinal))
        {
            return await base.GetPolicyAsync(policyName);
        }

        var permission = policyName[PolicyPrefix.Length..];
        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission))
            .Build();
    }
}

public static class PermissionEndpointExtensions
{
    /// <summary>
    /// Endpoint'i izinle korur: <c>.RequirePermission(Permissions.MilkRecordsCreate)</c>.
    /// Rol adıyla koruma yoktur; bilinmeyen (katalogda olmayan) izin uygulama açılırken hata verir, böylece yazım hatası sessizce kapıyı açık/kapalı bırakmaz.
    /// </summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        if (!PermissionCatalog.IsKnown(permission))
        {
            throw new ArgumentException($"'{permission}' izin kataloğunda tanımlı değil.", nameof(permission));
        }

        builder.RequireAuthorization(PermissionPolicyProvider.PolicyPrefix + permission);
        // OpenAPI'de 401/403 yanıtları görünsün (istemci tipleri için).
        builder.WithMetadata(
            new Microsoft.AspNetCore.Mvc.ProducesResponseTypeAttribute(StatusCodes.Status401Unauthorized),
            new Microsoft.AspNetCore.Mvc.ProducesResponseTypeAttribute(StatusCodes.Status403Forbidden));
        return builder;
    }

    /// <summary>
    /// Endpoint'i "şu izinlerden en az biri" ile korur. Her izin katalogda tanımlı olmalıdır (yazım hatası açılışta yakalanır).
    /// Birden fazla çağrı/RequirePermission ile birleştirilirse HEPSİ gerekir (AND); bu yöntem kendi içinde VEYA'dır.
    /// </summary>
    public static TBuilder RequireAnyPermission<TBuilder>(this TBuilder builder, params string[] permissions)
        where TBuilder : IEndpointConventionBuilder
    {
        if (permissions.Length == 0 || permissions.Any(p => !PermissionCatalog.IsKnown(p) || p.Contains('|')))
        {
            throw new ArgumentException("İzinlerin hepsi katalogda tanımlı olmalı ve en az bir izin verilmeli.", nameof(permissions));
        }

        builder.RequireAuthorization(PermissionPolicyProvider.AnyPolicyPrefix + string.Join('|', permissions));
        builder.WithMetadata(
            new Microsoft.AspNetCore.Mvc.ProducesResponseTypeAttribute(StatusCodes.Status401Unauthorized),
            new Microsoft.AspNetCore.Mvc.ProducesResponseTypeAttribute(StatusCodes.Status403Forbidden));
        return builder;
    }
}
