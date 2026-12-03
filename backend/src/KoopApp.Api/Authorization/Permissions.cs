namespace KoopApp.Api.Authorization;

/// <summary>
/// İzin adı sabitleri. Biçim: Modül.Kaynak.Eylem[.Kapsam]. Her sabit docs/roller-ve-izinler.md matrisindeki bir satıra karşılık gelir.
/// Kapsam son ekleri: Own (yalnızca kendi kaydı), All (tüm kayıtlar), diğerleri dipnotlu kısıtlardır.
/// Yeni izin eklerken: buraya sabit + PermissionCatalog'a tanım (açıklama, grup, varsayılan roller) eklenir; bkz. backend/README.md.
/// </summary>
public static class Permissions
{
    // --- Üyeler ve kullanıcılar ---
    public const string MembersRecordsViewOwn = "Members.Records.View.Own";
    public const string MembersRecordsViewAll = "Members.Records.View.All";
    public const string MembersRecordsViewBasic = "Members.Records.View.Basic"; // kasiyer: yalnızca ad + üye no
    public const string MembersRecordsManage = "Members.Records.Manage";
    public const string MembersRecordsImport = "Members.Records.Import";
    public const string MembersRecordsDeactivate = "Members.Records.Deactivate";
    public const string MembersPhoneChange = "Members.Phone.Change"; // belge ilke 10: Admin'de YOK
    public const string UsersRolesManage = "Users.Roles.Manage";
    public const string UsersRolesApproveFinancial = "Users.Roles.ApproveFinancial"; // belge ilke 9: yalnızca Yönetim Kurulu

    // --- Süt ---
    public const string MilkRecordsViewOwn = "Milk.Records.View.Own";
    public const string MilkRecordsViewAll = "Milk.Records.View.All";
    public const string MilkRecordsCreate = "Milk.Records.Create";
    public const string MilkRecordsEditOwnSameDay = "Milk.Records.Edit.OwnSameDay";
    public const string MilkRecordsEditAny = "Milk.Records.Edit.Any"; // yalnızca kilitli olmayan aylarda

    // --- Sözleşme, fiyat ve hizmet dönemleri ---
    public const string PricesCurrentView = "Prices.Current.View";
    public const string ContractsPricesManage = "Contracts.Prices.Manage";
    public const string ServicesPeriodsManage = "Services.Periods.Manage";

    // --- Talepler (yem, gübre/ilaç, su, makine) ---
    public const string RequestsRecordsCreateOwn = "Requests.Records.Create.Own";
    public const string RequestsRecordsCreateOnBehalf = "Requests.Records.Create.OnBehalf";
    public const string RequestsRecordsViewOwn = "Requests.Records.View.Own";
    public const string RequestsRecordsViewAll = "Requests.Records.View.All";
    public const string RequestsRecordsApprove = "Requests.Records.Approve";
    public const string RequestsRecordsMarkDelivered = "Requests.Records.MarkDelivered";

    // --- Alışveriş merkezi, borç ve depo ---
    public const string ShopTransactionsViewOwn = "Shop.Transactions.View.Own";
    public const string ShopTransactionsViewOwnEntries = "Shop.Transactions.View.OwnEntries"; // kasiyer: yalnızca kendi girdikleri
    public const string ShopTransactionsViewAll = "Shop.Transactions.View.All";
    public const string ShopTransactionsCreate = "Shop.Transactions.Create";
    public const string DebtAdvancesApprove = "Debt.Advances.Approve";
    public const string DebtAdvancesPay = "Debt.Advances.Pay"; // kasiyer: yalnızca onaylanmış borcu, onaylanan tutarı aşmadan (kural Faz 3'te iş mantığında)
    public const string WarehouseStockView = "Warehouse.Stock.View";
    public const string WarehouseStockMove = "Warehouse.Stock.Move";

    // --- Hakediş ve raporlar ---
    public const string SettlementsStatementsViewOwn = "Settlements.Statements.View.Own";
    public const string SettlementsStatementsViewAll = "Settlements.Statements.View.All";
    public const string SettlementsDraftsPrepare = "Settlements.Drafts.Prepare";
    public const string SettlementsMonthsApprove = "Settlements.Months.Approve";
    public const string ReportsExportsCreate = "Reports.Exports.Create";

    // --- Sistem ---
    public const string AuditViewAll = "Audit.View.All"; // Teknik izni de kapsar
    public const string AuditViewTechnical = "Audit.View.Technical"; // yalnızca teknik kayıtlar
    public const string NotificationsSmsManage = "Notifications.Sms.Manage";
    public const string SystemSettingsManage = "System.Settings.Manage";
}
