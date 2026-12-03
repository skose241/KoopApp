// İzin adları TEK yerde tutulur ve backend kataloğuyla (backend/src/KoopApp.Api/Authorization/Permissions.cs)
// birebir aynıdır. Neden: yetki kararı her zaman izin adıyla verilir, rol adıyla asla
// (docs/roller-ve-izinler.md ilke 1); dağınık dizgiler yazım hatasını sessiz bırakır.
// Backend'e izin eklendiğinde yalnızca burası güncellenir.
export const Permissions = {
  // Üyeler ve kullanıcılar
  MembersRecordsViewOwn: 'Members.Records.View.Own',
  MembersRecordsViewAll: 'Members.Records.View.All',
  MembersRecordsViewBasic: 'Members.Records.View.Basic',
  MembersRecordsManage: 'Members.Records.Manage',
  MembersRecordsImport: 'Members.Records.Import',
  MembersRecordsDeactivate: 'Members.Records.Deactivate',
  MembersPhoneChange: 'Members.Phone.Change',
  UsersRolesManage: 'Users.Roles.Manage',
  UsersRolesApproveFinancial: 'Users.Roles.ApproveFinancial',

  // Süt
  MilkRecordsViewOwn: 'Milk.Records.View.Own',
  MilkRecordsViewAll: 'Milk.Records.View.All',
  MilkRecordsCreate: 'Milk.Records.Create',
  MilkRecordsEditOwnSameDay: 'Milk.Records.Edit.OwnSameDay',
  MilkRecordsEditAny: 'Milk.Records.Edit.Any',

  // Sözleşme, fiyat ve hizmet dönemleri
  PricesCurrentView: 'Prices.Current.View',
  ContractsPricesManage: 'Contracts.Prices.Manage',
  ServicesPeriodsManage: 'Services.Periods.Manage',

  // Talepler
  RequestsRecordsCreateOwn: 'Requests.Records.Create.Own',
  RequestsRecordsCreateOnBehalf: 'Requests.Records.Create.OnBehalf',
  RequestsRecordsViewOwn: 'Requests.Records.View.Own',
  RequestsRecordsViewAll: 'Requests.Records.View.All',
  RequestsRecordsApprove: 'Requests.Records.Approve',
  RequestsRecordsMarkDelivered: 'Requests.Records.MarkDelivered',

  // Alışveriş merkezi, borç ve depo
  ShopTransactionsViewOwn: 'Shop.Transactions.View.Own',
  ShopTransactionsViewOwnEntries: 'Shop.Transactions.View.OwnEntries',
  ShopTransactionsViewAll: 'Shop.Transactions.View.All',
  ShopTransactionsCreate: 'Shop.Transactions.Create',
  DebtAdvancesApprove: 'Debt.Advances.Approve',
  DebtAdvancesPay: 'Debt.Advances.Pay',
  WarehouseStockView: 'Warehouse.Stock.View',
  WarehouseStockMove: 'Warehouse.Stock.Move',

  // Hakediş ve raporlar
  SettlementsStatementsViewOwn: 'Settlements.Statements.View.Own',
  SettlementsStatementsViewAll: 'Settlements.Statements.View.All',
  SettlementsDraftsPrepare: 'Settlements.Drafts.Prepare',
  SettlementsMonthsApprove: 'Settlements.Months.Approve',
  ReportsExportsCreate: 'Reports.Exports.Create',

  // Sistem
  AuditViewAll: 'Audit.View.All',
  AuditViewTechnical: 'Audit.View.Technical',
  NotificationsSmsManage: 'Notifications.Sms.Manage',
  SystemSettingsManage: 'System.Settings.Manage',
} as const;

export type PermissionName = (typeof Permissions)[keyof typeof Permissions];
