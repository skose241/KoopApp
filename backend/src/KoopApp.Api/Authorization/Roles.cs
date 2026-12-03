namespace KoopApp.Api.Authorization;

/// <summary>Sistem rollerinin kararlı teknik adları ve Türkçe görünen adları (docs/roller-ve-izinler.md).</summary>
// DİKKAT: Bu adlar yalnızca seed ve tanıtım içindir. Yetki kontrolü ASLA rol adıyla yapılmaz (RequireRole/IsInRole yasak);
// kontrol her zaman izin üzerinden yapılır. Neden: kooperatif bir rolün yetkisini değiştirmek istediğinde kod değişmesin.
public static class Roles
{
    public const string Farmer = "Farmer";
    public const string Employee = "Employee";
    public const string Cashier = "Cashier";
    public const string Accounting = "Accounting";
    public const string Board = "Board";
    public const string Admin = "Admin";

    public static IReadOnlyList<RoleDefinition> All { get; } =
    [
        new(Farmer, "Çiftçi"),
        new(Employee, "Çalışan"),
        new(Cashier, "Kasiyer"),
        new(Accounting, "Muhasebe"),
        new(Board, "Yönetim Kurulu"),
        new(Admin, "Admin"),
    ];
}

public sealed record RoleDefinition(string Name, string DisplayName);
