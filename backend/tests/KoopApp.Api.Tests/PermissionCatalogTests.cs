using System.Reflection;
using System.Text.RegularExpressions;
using KoopApp.Api.Authorization;
using KoopApp.Api.Tests.Support;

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
    public void FinancialFlag_CoversMilkShopDebtAndSettlementPermissions_ExceptOwnScope()
    {
        // "Mali" işareti unutulursa Admin testi anlamsızlaşır; bu yüzden ada göre de denetlenir. İstisna: yalnızca KENDİ kaydı (".Own")
        // kapsamındaki izinler mali SAYILMAZ (belge, ilke 9).
        var financialModules = new[] { "Milk.", "Shop.", "Debt.", "Settlements." };
        var inModules = PermissionCatalog.All.Where(p => financialModules.Any(m => p.Name.StartsWith(m, StringComparison.Ordinal))).ToList();

        var unflagged = inModules.Where(p => !p.Name.EndsWith(".Own", StringComparison.Ordinal) && !p.IsFinancial).Select(p => p.Name).ToList();
        var wronglyFlagged = inModules.Where(p => p.Name.EndsWith(".Own", StringComparison.Ordinal) && p.IsFinancial).Select(p => p.Name).ToList();

        Assert.Empty(unflagged);
        Assert.Empty(wronglyFlagged);
    }

    [Fact]
    public void OwnScopePermissions_AndPriceViewing_AreNeverFinancial()
    {
        var wrong = PermissionCatalog.All
            .Where(p => (p.Name.EndsWith(".Own", StringComparison.Ordinal) || p.Name == Permissions.PricesCurrentView) && p.IsFinancial)
            .Select(p => p.Name);

        Assert.Empty(wrong);
    }

    [Fact]
    public void FinancialPermissions_AreExactlyThoseOfPrinciple9()
    {
        // Belge, ilke 9: süt, sözleşme/fiyat girişi, alışveriş/borç, hakediş, mali raporlar, açılış bakiyesi (Excel içe aktarma).
        // Denetim kaydının tamamı da mali kayıtların eski/yeni değerlerini gösterdiği için mali sayılır.
        var expected = new[]
        {
            Permissions.MilkRecordsViewAll, Permissions.MilkRecordsCreate, Permissions.MilkRecordsEditOwnSameDay, Permissions.MilkRecordsEditAny,
            Permissions.ContractsPricesManage,
            Permissions.ShopTransactionsViewOwnEntries, Permissions.ShopTransactionsViewAll, Permissions.ShopTransactionsCreate,
            Permissions.DebtAdvancesApprove, Permissions.DebtAdvancesPay,
            Permissions.SettlementsStatementsViewAll, Permissions.SettlementsDraftsPrepare, Permissions.SettlementsMonthsApprove,
            Permissions.ReportsExportsCreate, Permissions.MembersRecordsImport, Permissions.AuditViewAll,
        };

        var actual = PermissionCatalog.All.Where(p => p.IsFinancial).Select(p => p.Name);

        Assert.Equal(expected.Order(), actual.Order());
    }

    [Fact]
    public void FinancialRoles_AreEmployeeCashierAccountingBoard_AndNotFarmerOrAdmin()
    {
        // Mali rol = izin İÇERİĞİNE göre (rol adına değil): en az bir mali izin içeren rol.
        var financialRoles = Roles.All
            .Where(r => RoleClassification.IsFinancial(PermissionCatalog.DefaultRolePermissions[r.Name]))
            .Select(r => r.Name);

        Assert.Equal(
            new[] { Roles.Employee, Roles.Cashier, Roles.Accounting, Roles.Board }.Order(),
            financialRoles.Order());
        Assert.False(RoleClassification.IsFinancial(PermissionCatalog.DefaultRolePermissions[Roles.Farmer]));
        Assert.False(RoleClassification.IsFinancial(PermissionCatalog.DefaultRolePermissions[Roles.Admin]));
    }

    [Fact]
    public void FinancialRoles_MatchWhatThePrinciple9OfTheDocumentStates()
    {
        var fromCatalog = Roles.All
            .Where(r => RoleClassification.IsFinancial(PermissionCatalog.DefaultRolePermissions[r.Name]))
            .Select(r => r.Name)
            .ToHashSet();

        Assert.Equal(PermissionDocument.ReadFinancialRolesFromPrinciple9().Order(), fromCatalog.Order());
    }

    [Fact]
    public void NewPermissions_FollowTheDocument_PhoneNotForAdmin_ApprovalOnlyForBoard()
    {
        Assert.Equal(new[] { Roles.Accounting, Roles.Employee }, PermissionCatalog.All.Single(p => p.Name == Permissions.MembersPhoneChange).DefaultRoles.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Roles.Admin, PermissionCatalog.All.Single(p => p.Name == Permissions.MembersPhoneChange).DefaultRoles);
        Assert.Equal([Roles.Board], PermissionCatalog.All.Single(p => p.Name == Permissions.UsersRolesApproveFinancial).DefaultRoles);
    }

    // Belge matrisindeki satır başlığı -> katalog izni eşlemesi. YALNIZCA "hangi satır hangi izin" eşlemesi burada durur; kimin hangi izne
    // sahip olduğu (✅/👤 işaretleri) belgenin kendisinden OKUNUR. Own: 👤 hücresi, All: ✅ hücresi; ByRole: o rol için ✅ farklı bir izne denk gelir.
    private sealed record RowMap(string? Own = null, string? All = null, Dictionary<string, string>? ByRole = null);

    private static readonly Dictionary<string, RowMap> DocumentRows = new()
    {
        ["Üye bilgilerini görüntüleme"] = new(Permissions.MembersRecordsViewOwn, Permissions.MembersRecordsViewAll, new() { [Roles.Cashier] = Permissions.MembersRecordsViewBasic }),
        ["Üye ekleme/düzenleme"] = new(All: Permissions.MembersRecordsManage),
        ["Excel'den içe aktarma (üye listesi, fiyat geçmişi, geçmiş süt kayıtları)"] = new(All: Permissions.MembersRecordsImport),
        ["Üyeyi pasifleştirme"] = new(All: Permissions.MembersRecordsDeactivate),
        ["Telefon numarasını değiştirme"] = new(All: Permissions.MembersPhoneChange),
        ["Kullanıcı ve rol yönetimi"] = new(All: Permissions.UsersRolesManage),
        ["Mali rol atamasını onaylama"] = new(All: Permissions.UsersRolesApproveFinancial),
        ["Süt kayıtlarını görüntüleme"] = new(Permissions.MilkRecordsViewOwn, Permissions.MilkRecordsViewAll),
        ["Günlük süt kaydı girme"] = new(All: Permissions.MilkRecordsCreate),
        ["Kendi girdiği süt kaydını aynı gün içinde düzeltme veya silme"] = new(All: Permissions.MilkRecordsEditOwnSameDay),
        ["Herhangi bir süt kaydını ekleme (geçmiş tarihli dahil), düzeltme veya silme (kilitli olmayan aylarda)"] = new(All: Permissions.MilkRecordsEditAny),
        ["Güncel fiyatları ve fiyat geçmişini görme"] = new(All: Permissions.PricesCurrentView),
        ["Sözleşme ve fiyat girme"] = new(All: Permissions.ContractsPricesManage),
        ["Hizmet dönemlerini ve su/makine kurallarını tanımlama"] = new(All: Permissions.ServicesPeriodsManage),
        ["Talep oluşturma"] = new(Permissions.RequestsRecordsCreateOwn, Permissions.RequestsRecordsCreateOnBehalf),
        ["Talepleri görüntüleme"] = new(Permissions.RequestsRecordsViewOwn, Permissions.RequestsRecordsViewAll),
        ["Talep onaylama / su yerleştirme / makine onayı"] = new(All: Permissions.RequestsRecordsApprove),
        ["Depoda teslim edildi olarak işaretleme"] = new(All: Permissions.RequestsRecordsMarkDelivered),
        ["Alışveriş/borç hareketlerini görme"] = new(Permissions.ShopTransactionsViewOwn, Permissions.ShopTransactionsViewAll, new() { [Roles.Cashier] = Permissions.ShopTransactionsViewOwnEntries }),
        ["Alışveriş (veresiye) işlemi girme"] = new(All: Permissions.ShopTransactionsCreate),
        ["Nakit borç (avans) onaylama"] = new(All: Permissions.DebtAdvancesApprove),
        ["Onaylanmış nakit borcu ödeme (fiş girme)"] = new(All: Permissions.DebtAdvancesPay),
        ["Depo stoğunu görme"] = new(All: Permissions.WarehouseStockView),
        ["Stok giriş/çıkış kaydı"] = new(All: Permissions.WarehouseStockMove),
        ["Hakediş dökümünü görme"] = new(Permissions.SettlementsStatementsViewOwn, Permissions.SettlementsStatementsViewAll),
        ["Aylık hakedişi hesaplatma ve hazırlama (taslak)"] = new(All: Permissions.SettlementsDraftsPrepare),
        ["Hakedişi onaylama ve ayı kilitleme"] = new(All: Permissions.SettlementsMonthsApprove),
        ["Raporlar ve Excel/PDF dışa aktarma"] = new(All: Permissions.ReportsExportsCreate),
        ["İşlem kayıtlarını (audit) görüntüleme"] = new(All: Permissions.AuditViewAll, ByRole: new() { [Roles.Admin] = Permissions.AuditViewTechnical }),
        ["SMS gönderimi ve bildirim ayarları"] = new(All: Permissions.NotificationsSmsManage),
        ["Sistem ayarları"] = new(All: Permissions.SystemSettingsManage),
    };

    /// <summary>Belgedeki matristen, rol başına beklenen izin kümesi.</summary>
    private static Dictionary<string, HashSet<string>> ExpectedFromDocument()
    {
        var expected = Roles.All.ToDictionary(r => r.Name, _ => new HashSet<string>(StringComparer.Ordinal));
        foreach (var row in PermissionDocument.ReadMatrix())
        {
            Assert.True(DocumentRows.TryGetValue(row.Label, out var map),
                $"Belgede yeni/yeniden adlandırılmış satır var, test eşlemesi (DocumentRows) güncellenmeli: '{row.Label}'");

            foreach (var (role, cell) in row.ByRole)
            {
                string? permission = cell switch
                {
                    PermissionDocument.Cell.Own => map!.Own,
                    PermissionDocument.Cell.Yes => map!.ByRole?.GetValueOrDefault(role) ?? map.All,
                    _ => null,
                };

                if (cell != PermissionDocument.Cell.None)
                {
                    Assert.True(permission is not null, $"'{row.Label}' / {role}: belgedeki {cell} işaretine karşılık gelen izin eşlemesi yok.");
                    expected[role].Add(permission!);
                }
            }
        }

        return expected;
    }

    [Fact]
    public void EveryCatalogPermission_IsCoveredByARowOfTheDocument()
    {
        var mapped = DocumentRows.Values
            .SelectMany(m => new[] { m.Own, m.All }.Concat(m.ByRole?.Values.Select(v => (string?)v) ?? Enumerable.Empty<string?>()))
            .Where(p => p is not null)
            .ToHashSet();

        var catalogNotInDocument = PermissionCatalog.All.Select(p => p.Name).Where(n => !mapped.Contains(n)).ToList();
        var documentNotMapped = PermissionDocument.ReadMatrix().Select(r => r.Label).Where(l => !DocumentRows.ContainsKey(l)).ToList();

        Assert.Empty(catalogNotInDocument);
        Assert.Empty(documentNotMapped);
    }

    [Theory]
    [InlineData(Roles.Farmer)]
    [InlineData(Roles.Employee)]
    [InlineData(Roles.Cashier)]
    [InlineData(Roles.Accounting)]
    [InlineData(Roles.Board)]
    [InlineData(Roles.Admin)]
    public void DefaultRolePermissions_MatchTheDocumentMatrix(string role)
    {
        // Beklenen kümeyi test değil, docs/roller-ve-izinler.md üretir.
        var expected = ExpectedFromDocument()[role].Order(StringComparer.Ordinal).ToList();
        var actual = PermissionCatalog.DefaultRolePermissions[role].Order(StringComparer.Ordinal).ToList();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void IsKnown_RejectsUnknownPermission()
    {
        Assert.True(PermissionCatalog.IsKnown(Permissions.MilkRecordsCreate));
        Assert.False(PermissionCatalog.IsKnown("Milk.Records.Typo"));
    }
}
