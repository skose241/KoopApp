using System.Reflection;
using System.Text.RegularExpressions;
using KoopApp.Api.Authorization;

namespace KoopApp.Api.Tests;

public partial class PermissionCatalogTests
{
    [GeneratedRegex(@"^[A-Z][A-Za-z]+(\.[A-Z][A-Za-z]+){2,3}$")]
    private static partial Regex NameFormat();

    private static IEnumerable<string> ConstantNames() => typeof(Permissions)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void EveryConstant_IsInCatalog_AndViceVersa()
    {
        var constants = ConstantNames().Order().ToList();
        var catalog = PermissionCatalog.All.Select(p => p.Name).Order().ToList();

        Assert.Equal(constants, catalog);
    }

    [Fact]
    public void Names_AreUnique_AndFollowModuleResourceActionFormat()
    {
        var names = PermissionCatalog.All.Select(p => p.Name).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, n => Assert.Matches(NameFormat(), n));
    }

    [Fact]
    public void EveryPermission_HasDescriptionAndGroup()
    {
        Assert.All(PermissionCatalog.All, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Description), p.Name);
            Assert.False(string.IsNullOrWhiteSpace(p.Group), p.Name);
        });
    }

    [Fact]
    public void EveryPermission_IsAssignedToAtLeastOneRole()
    {
        Assert.All(PermissionCatalog.All, p => Assert.NotEmpty(p.DefaultRoles));
    }

    [Fact]
    public void EveryDefaultRole_IsAKnownRole()
    {
        var known = Roles.All.Select(r => r.Name).ToHashSet();
        Assert.All(PermissionCatalog.All, p => Assert.All(p.DefaultRoles, r => Assert.Contains(r, known)));
    }

    [Fact]
    public void EveryRole_HasAtLeastOnePermission_AndADisplayName()
    {
        Assert.Equal(6, Roles.All.Count);
        Assert.All(Roles.All, role =>
        {
            Assert.False(string.IsNullOrWhiteSpace(role.DisplayName));
            Assert.NotEmpty(PermissionCatalog.DefaultRolePermissions[role.Name]);
        });
    }

    [Fact]
    public void AdminRole_ContainsNoFinancialPermission()
    {
        // Belge, ilke 8: Admin süt, borç/alışveriş ve hakediş verilerini göremez ve değiştiremez.
        var adminFinancial = PermissionCatalog.All
            .Where(p => p.IsFinancial && p.DefaultRoles.Contains(Roles.Admin))
            .Select(p => p.Name)
            .ToList();

        Assert.Empty(adminFinancial);
    }

    [Fact]
    public void FinancialFlag_CoversMilkShopDebtAndSettlementPermissions()
    {
        // "Mali" işareti unutulursa yukarıdaki Admin testi anlamsızlaşır; bu yüzden ada göre de denetlenir.
        var financialModules = new[] { "Milk.", "Shop.", "Debt.", "Settlements." };
        var unflagged = PermissionCatalog.All
            .Where(p => financialModules.Any(m => p.Name.StartsWith(m, StringComparison.Ordinal)) && !p.IsFinancial)
            .Select(p => p.Name);

        Assert.Empty(unflagged);
    }

    // docs/roller-ve-izinler.md matrisinin bağımsız bir kopyası. Katalog değişirse bu liste de BİLİNÇLİ olarak değişmelidir;
    // yani matris ile kod birlikte güncellenir (önce belge, sonra kod).
    public static TheoryData<string, string[]> DocumentMatrix => new()
    {
        { Roles.Farmer, [
            Permissions.MembersRecordsViewOwn, Permissions.MilkRecordsViewOwn, Permissions.PricesCurrentView,
            Permissions.RequestsRecordsCreateOwn, Permissions.RequestsRecordsViewOwn, Permissions.ShopTransactionsViewOwn,
            Permissions.WarehouseStockView, Permissions.SettlementsStatementsViewOwn] },
        { Roles.Employee, [
            Permissions.MembersRecordsViewAll, Permissions.MilkRecordsViewAll, Permissions.MilkRecordsCreate,
            Permissions.MilkRecordsEditOwnSameDay, Permissions.PricesCurrentView, Permissions.RequestsRecordsCreateOnBehalf,
            Permissions.RequestsRecordsViewAll, Permissions.RequestsRecordsApprove, Permissions.RequestsRecordsMarkDelivered,
            Permissions.WarehouseStockView, Permissions.WarehouseStockMove] },
        { Roles.Cashier, [
            Permissions.MembersRecordsViewBasic, Permissions.PricesCurrentView, Permissions.ShopTransactionsViewOwnEntries,
            Permissions.ShopTransactionsCreate, Permissions.DebtAdvancesPay, Permissions.WarehouseStockView] },
        { Roles.Accounting, [
            Permissions.MembersRecordsViewAll, Permissions.MembersRecordsManage, Permissions.MembersRecordsImport,
            Permissions.MilkRecordsViewAll, Permissions.MilkRecordsEditAny, Permissions.PricesCurrentView,
            Permissions.ContractsPricesManage, Permissions.RequestsRecordsViewAll, Permissions.ShopTransactionsViewAll,
            Permissions.DebtAdvancesApprove, Permissions.WarehouseStockView, Permissions.WarehouseStockMove,
            Permissions.SettlementsStatementsViewAll, Permissions.SettlementsDraftsPrepare, Permissions.ReportsExportsCreate] },
        { Roles.Board, [
            Permissions.MembersRecordsViewAll, Permissions.MembersRecordsDeactivate, Permissions.MilkRecordsViewAll,
            Permissions.PricesCurrentView, Permissions.ServicesPeriodsManage, Permissions.RequestsRecordsViewAll,
            Permissions.ShopTransactionsViewAll, Permissions.WarehouseStockView, Permissions.SettlementsStatementsViewAll,
            Permissions.SettlementsMonthsApprove, Permissions.ReportsExportsCreate, Permissions.AuditViewAll] },
        { Roles.Admin, [
            Permissions.MembersRecordsViewAll, Permissions.MembersRecordsManage, Permissions.MembersRecordsImport,
            Permissions.MembersRecordsDeactivate, Permissions.UsersRolesManage, Permissions.PricesCurrentView,
            Permissions.WarehouseStockView, Permissions.AuditViewTechnical, Permissions.NotificationsSmsManage,
            Permissions.SystemSettingsManage] },
    };

    [Theory]
    [MemberData(nameof(DocumentMatrix))]
    public void DefaultRolePermissions_MatchTheDocumentMatrix(string role, string[] expected)
    {
        var actual = PermissionCatalog.DefaultRolePermissions[role].Order().ToList();

        Assert.Equal(expected.Order().ToList(), actual);
    }

    [Fact]
    public void IsKnown_RejectsUnknownPermission()
    {
        Assert.True(PermissionCatalog.IsKnown(Permissions.MilkRecordsCreate));
        Assert.False(PermissionCatalog.IsKnown("Milk.Records.Typo"));
    }
}
