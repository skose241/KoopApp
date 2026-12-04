namespace KoopApp.Api.Authorization;

/// <summary>Bir rolün sınıflandırması (rol adına değil, izin İÇERİĞİNE göre).</summary>
/// <param name="IsFinancial">En az bir mali izin içeriyor mu (belge, ilke 9: "mali rol").</param>
/// <param name="IsAdmin">Kullanıcı/rol yönetimi iznini taşıyor mu (teknik yönetici rolü).</param>
public readonly record struct RoleKind(bool IsFinancial, bool IsAdmin)
{
    /// <summary>Hem mali hem Admin olan bir rol var olmamalıdır (ilke 8). Varsa hiçbir kişiye atanamaz.</summary>
    public bool IsContradictory => IsFinancial && IsAdmin;
}

/// <summary>
/// Rol sınıflandırması ve "Admin rolü + mali rol birleşemez" kuralının saf (veritabanından bağımsız) hali.
/// Kod tek yerde: öneri anı, onay anı, doğrudan atama ve açılış denetimi hep bu sınıfı kullanır; kural testlerle sabitlenmiştir.
/// </summary>
// KARAR: "Admin rolü" ve "mali rol" ADLA değil izinle tanınır (ilke 1 + 9). Admin'lik = Users.Roles.Manage izni; mali = katalogda
// IsFinancial işaretli en az bir izin. Böylece kooperatif rol adlarını değiştirse ya da yeni rol eklese kural bozulmaz.
public static class RoleClassification
{
    public static bool IsFinancial(IEnumerable<string> permissions) => permissions.Any(PermissionCatalog.IsFinancial);

    public static bool IsAdmin(IEnumerable<string> permissions) => permissions.Contains(Permissions.UsersRolesManage, StringComparer.Ordinal);

    public static RoleKind Classify(IReadOnlyCollection<string> permissions) => new(IsFinancial(permissions), IsAdmin(permissions));

    /// <summary>
    /// Kişide <paramref name="existing"/> roller varken <paramref name="candidate"/> rolü de olursa Admin–mali birleşimi oluşur mu?
    /// (Kişinin sonuçta hem Admin hem mali rolü olması.) Roller zaten tek başına çelişkiliyse de true döner.
    /// </summary>
    public static bool WouldCombineAdminWithFinancial(IEnumerable<RoleKind> existing, RoleKind candidate)
    {
        var all = existing.Append(candidate).ToList();
        return all.Any(r => r.IsAdmin) && all.Any(r => r.IsFinancial);
    }
}

/// <summary>Admin rolüne mali izin verilmeye çalışıldı (belge, ilke 8). Bu bir programlama/veri hatasıdır; uygulama açılmaz.</summary>
public sealed class AdminFinancialPermissionException(string message) : InvalidOperationException(message);

/// <summary>
/// Sunucu kuralı (belge ilke 8): Admin rolü mali izin taşıyamaz. Kural TEK yerdedir; seed, migration sonrası açılış denetimi ve
/// (ileride yazılacak) rol izni düzenleme ucu bunu çağırır.
/// </summary>
public static class AdminFinancialGuard
{
    /// <summary>
    /// Rol Admin ise (adı <see cref="Roles.Admin"/> ya da kullanıcı/rol yönetimi izni var) ve izinlerinden biri mali ise hata fırlatır.
    /// Rol ADI burada yalnızca ek güvence içindir: Admin rolü izinlerini sonradan değiştirilse bile mali izin alamaz.
    /// </summary>
    public static void EnsureAllowed(string roleName, IReadOnlyCollection<string> permissions)
    {
        var isAdminRole = string.Equals(roleName, Roles.Admin, StringComparison.Ordinal) || RoleClassification.IsAdmin(permissions);
        if (!isAdminRole)
        {
            return;
        }

        var financial = permissions.Where(PermissionCatalog.IsFinancial).Order(StringComparer.Ordinal).ToList();
        if (financial.Count > 0)
        {
            throw new AdminFinancialPermissionException(
                $"'{roleName}' rolü Admin niteliğinde (belge, ilke 8) ve mali izin taşıyamaz: {string.Join(", ", financial)}.");
        }
    }
}
