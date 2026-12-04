namespace KoopApp.Api.Authorization;

/// <summary>
/// İzin tanımı. Group: arayüzde (rol yönetimi ekranı) izinleri kümelemek için Türkçe başlık.
/// IsFinancial: BAŞKALARININ mali verisini gören ya da değiştiren izin (belge, ilke 9): süt, sözleşme/fiyat girişi, alışveriş/borç, hakediş,
/// mali raporlar, açılış bakiyesi, Excel içe aktarma. Yalnızca KENDİ kaydı (Own) kapsamındaki izinler ve fiyat görme mali sayılmaz.
/// Mali izin içeren rol "mali rol"dür (bkz. RoleClassification); Admin'e hiçbir zaman verilmez (ilke 8) ve bu bir testle + açılış denetimiyle korunur.
/// </summary>
public sealed record PermissionDefinition(
    string Name,
    string Description,
    string Group,
    bool IsFinancial,
    IReadOnlyList<string> DefaultRoles);

/// <summary>
/// İzin kataloğu: izinlerin açıklaması ve hangi role varsayılan olarak verildiği.
/// Varsayılanlar docs/roller-ve-izinler.md matrisiyle birebir aynı olmalıdır (testlerle korunur).
/// </summary>
public static class PermissionCatalog
{
    private const string GroupMembers = "Üyeler ve kullanıcılar";
    private const string GroupMilk = "Süt";
    private const string GroupPrices = "Sözleşme, fiyat ve hizmet dönemleri";
    private const string GroupRequests = "Talepler";
    private const string GroupShop = "Alışveriş merkezi, borç ve depo";
    private const string GroupSettlements = "Hakediş ve raporlar";
    private const string GroupSystem = "Sistem";

    private const string F = Roles.Farmer;
    private const string E = Roles.Employee;
    private const string C = Roles.Cashier;
    private const string A = Roles.Accounting;
    private const string B = Roles.Board;
    private const string Ad = Roles.Admin;

    private static PermissionDefinition P(string name, string description, string group, bool financial, params string[] roles)
        => new(name, description, group, financial, roles);

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        // --- Üyeler ve kullanıcılar ---
        P(Permissions.MembersRecordsViewOwn, "Kendi üye bilgilerini görüntüleme", GroupMembers, false, F),
        P(Permissions.MembersRecordsViewAll, "Tüm üyelerin bilgilerini görüntüleme", GroupMembers, false, E, A, B, Ad),
        P(Permissions.MembersRecordsViewBasic, "Üyelerin yalnızca temel bilgisini (ad, üye no) görme; TC ve telefon görünmez", GroupMembers, false, C),
        P(Permissions.MembersRecordsManage, "Üye ekleme ve düzenleme", GroupMembers, false, A, Ad),
        // Açılış bakiyesi (mali veri) içerdiği için MALİ (belge dipnot 5).
        P(Permissions.MembersRecordsImport, "Excel'den içe aktarma (üye listesi, fiyat geçmişi, geçmiş süt kayıtları)", GroupMembers, true, A),
        P(Permissions.MembersRecordsDeactivate, "Üyeyi pasifleştirme", GroupMembers, false, B, Ad),
        P(Permissions.MembersPhoneChange, "Kişinin telefon numarasını değiştirme (yeni telefona SMS doğrulaması; aktif hesapta 72 saat PIN sıfırlama beklemesi)", GroupMembers, false, E, A),
        P(Permissions.UsersRolesManage, "Kullanıcı ve rol yönetimi (personel hesabı açma, rol atama/kaldırma, mali rol önerme)", GroupMembers, false, Ad),
        P(Permissions.UsersRolesApproveFinancial, "Mali rol atama önerisini onaylama/reddetme", GroupMembers, false, B),

        // --- Süt ---
        P(Permissions.MilkRecordsViewOwn, "Kendi süt kayıtlarını görüntüleme", GroupMilk, false, F),
        P(Permissions.MilkRecordsViewAll, "Tüm süt kayıtlarını görüntüleme", GroupMilk, true, E, A, B),
        P(Permissions.MilkRecordsCreate, "Günlük süt kaydı girme", GroupMilk, true, E),
        P(Permissions.MilkRecordsEditOwnSameDay, "Kendi girdiği süt kaydını aynı gün içinde düzeltme veya silme", GroupMilk, true, E),
        P(Permissions.MilkRecordsEditAny, "Herhangi bir süt kaydını ekleme (geçmiş tarihli dahil), düzeltme veya silme (kilitli olmayan aylarda)", GroupMilk, true, A),

        // --- Sözleşme, fiyat ve hizmet dönemleri ---
        P(Permissions.PricesCurrentView, "Güncel fiyatları ve fiyat geçmişini görme", GroupPrices, false, F, E, C, A, B, Ad),
        P(Permissions.ContractsPricesManage, "Ürün, sözleşme/firma ve fiyat girme; yanlış fiyatı gerekçeyle iptal etme", GroupPrices, true, A),
        P(Permissions.ServicesPeriodsManage, "Hizmet dönemlerini ve su/makine kurallarını tanımlama", GroupPrices, false, B),

        // --- Talepler ---
        P(Permissions.RequestsRecordsCreateOwn, "Kendi adına talep oluşturma (yem, gübre/ilaç, su, makine)", GroupRequests, false, F),
        P(Permissions.RequestsRecordsCreateOnBehalf, "Çiftçi adına talep oluşturma", GroupRequests, false, E),
        P(Permissions.RequestsRecordsViewOwn, "Kendi taleplerini görüntüleme", GroupRequests, false, F),
        P(Permissions.RequestsRecordsViewAll, "Tüm talepleri görüntüleme", GroupRequests, false, E, A, B),
        P(Permissions.RequestsRecordsApprove, "Talep onaylama, su yerleştirme, makine onayı", GroupRequests, false, E),
        P(Permissions.RequestsRecordsMarkDelivered, "Depoda teslim edildi olarak işaretleme", GroupRequests, false, E),

        // --- Alışveriş merkezi, borç ve depo ---
        P(Permissions.ShopTransactionsViewOwn, "Kendi alışveriş ve borç hareketlerini görme", GroupShop, false, F),
        P(Permissions.ShopTransactionsViewOwnEntries, "Alışveriş hareketlerinden yalnızca kendi girdiklerini görme", GroupShop, true, C),
        P(Permissions.ShopTransactionsViewAll, "Tüm alışveriş ve borç hareketlerini görme", GroupShop, true, A, B),
        P(Permissions.ShopTransactionsCreate, "Alışveriş (veresiye) işlemi girme", GroupShop, true, C),
        P(Permissions.DebtAdvancesApprove, "Nakit borç (avans) onaylama", GroupShop, true, A),
        P(Permissions.DebtAdvancesPay, "Onaylanmış nakit borcu ödeme (fiş girme); yalnızca onaylı talep, onaylanan tutarı aşmadan", GroupShop, true, C),
        P(Permissions.WarehouseStockView, "Depo stoğunu görme", GroupShop, false, F, E, C, A, B, Ad),
        P(Permissions.WarehouseStockMove, "Stok giriş/çıkış kaydı", GroupShop, false, E, A),

        // --- Hakediş ve raporlar ---
        P(Permissions.SettlementsStatementsViewOwn, "Kendi hakediş dökümünü görme", GroupSettlements, false, F),
        P(Permissions.SettlementsStatementsViewAll, "Tüm hakediş dökümlerini görme", GroupSettlements, true, A, B),
        P(Permissions.SettlementsDraftsPrepare, "Aylık hakedişi hesaplatma ve hazırlama (taslak)", GroupSettlements, true, A),
        P(Permissions.SettlementsMonthsApprove, "Hakedişi onaylama ve ayı kilitleme", GroupSettlements, true, B),
        P(Permissions.ReportsExportsCreate, "Raporlar ve Excel/PDF dışa aktarma", GroupSettlements, true, A, B),

        // --- Sistem ---
        P(Permissions.AuditViewAll, "İşlem kayıtlarının tamamını görüntüleme (mali kayıtların eski/yeni değerleri dahil; teknik kayıtları da kapsar)", GroupSystem, true, B),
        P(Permissions.AuditViewTechnical, "Yalnızca teknik işlem kayıtlarını görüntüleme (giriş, rol değişikliği vb.)", GroupSystem, false, Ad),
        P(Permissions.NotificationsSmsManage, "SMS gönderimi ve bildirim ayarları", GroupSystem, false, Ad),
        P(Permissions.SystemSettingsManage, "Sistem ayarları", GroupSystem, false, Ad),
    ];

    private static readonly Dictionary<string, PermissionDefinition> ByName = All.ToDictionary(p => p.Name, StringComparer.Ordinal);

    /// <summary>İzin mali mi? Katalogda olmayan (bilinmeyen) izin mali SAYILMAZ; bilinmeyen izni hiçbir uç nokta istemez.</summary>
    public static bool IsFinancial(string permission) => ByName.TryGetValue(permission, out var definition) && definition.IsFinancial;

    private static readonly HashSet<string> Names = All.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

    public static bool IsKnown(string permission) => Names.Contains(permission);

    /// <summary>Rolün varsayılan izin adları (seed bunu kullanır).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> DefaultRolePermissions { get; } =
        Roles.All.ToDictionary(
            role => role.Name,
            role => (IReadOnlyList<string>)All.Where(p => p.DefaultRoles.Contains(role.Name)).Select(p => p.Name).ToList());
}
