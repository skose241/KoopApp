using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Users;

namespace KoopApp.Api.Tests;

/// <summary>Mali rol / Admin rolü sınıflandırması ve "Admin + mali birleşemez" ile "Admin'e mali izin eklenemez" kurallarının saf testleri.</summary>
public class RoleClassificationTests
{
    private static RoleKind Kind(string role) => RoleClassification.Classify(PermissionCatalog.DefaultRolePermissions[role].ToList());

    [Fact]
    public void DefaultRoles_AreClassifiedByPermissionContent()
    {
        Assert.False(Kind(Roles.Farmer).IsFinancial);
        Assert.False(Kind(Roles.Farmer).IsAdmin);
        Assert.True(Kind(Roles.Employee).IsFinancial);
        Assert.True(Kind(Roles.Cashier).IsFinancial);
        Assert.True(Kind(Roles.Accounting).IsFinancial);
        Assert.True(Kind(Roles.Board).IsFinancial);
        Assert.False(Kind(Roles.Admin).IsFinancial);
        Assert.True(Kind(Roles.Admin).IsAdmin);
        Assert.Equal(new[] { Roles.Admin }, Roles.All.Where(r => Kind(r.Name).IsAdmin).Select(r => r.Name));
        Assert.DoesNotContain(Roles.All, r => Kind(r.Name).IsContradictory);
    }

    [Fact]
    public void RoleWithAnyFinancialPermission_IsFinancial_EvenWithOddName()
    {
        // Rol adına bakılmaz: Farmer adlı olsa da mali izin içeren paket mali roldür.
        Assert.True(RoleClassification.IsFinancial([Permissions.PricesCurrentView, Permissions.MilkRecordsViewAll]));
        Assert.False(RoleClassification.IsFinancial([Permissions.PricesCurrentView, Permissions.MilkRecordsViewOwn]));
        Assert.False(RoleClassification.IsFinancial(["Bilinmeyen.Izin.Adi"]));
    }

    [Theory]
    [InlineData(true, false, false, true, true)]   // Admin varken mali rol
    [InlineData(false, true, true, false, true)]   // mali rol varken Admin rolü
    [InlineData(false, false, true, false, false)] // mali olmayan hiçbir şey yokken Admin rolü
    [InlineData(false, true, false, true, false)]  // mali + mali
    [InlineData(true, false, true, false, false)]  // Admin + Admin
    public void AdminAndFinancial_CannotCombine(bool existingAdmin, bool existingFinancial, bool candidateAdmin, bool candidateFinancial, bool expectedConflict)
    {
        var existing = new[] { new RoleKind(existingFinancial, existingAdmin) };

        Assert.Equal(expectedConflict, RoleClassification.WouldCombineAdminWithFinancial(existing, new RoleKind(candidateFinancial, candidateAdmin)));
    }

    [Fact]
    public void CombinationRule_UsesAllExistingRoles()
    {
        // Çiftçi (mali değil) + Admin -> serbest; üstüne mali rol -> çakışma.
        var existing = new[] { Kind(Roles.Farmer), Kind(Roles.Admin) };

        Assert.False(RoleClassification.WouldCombineAdminWithFinancial(existing, Kind(Roles.Farmer)));
        Assert.True(RoleClassification.WouldCombineAdminWithFinancial(existing, Kind(Roles.Accounting)));
    }

    [Fact]
    public void AdminFinancialGuard_AcceptsDefaultSeed()
    {
        foreach (var role in Roles.All)
        {
            AdminFinancialGuard.EnsureAllowed(role.Name, PermissionCatalog.DefaultRolePermissions[role.Name].ToList());
        }
    }

    [Fact]
    public void AdminFinancialGuard_RejectsFinancialPermissionOnAdminByName()
    {
        var permissions = PermissionCatalog.DefaultRolePermissions[Roles.Admin].Append(Permissions.MilkRecordsViewAll).ToList();

        var ex = Assert.Throws<AdminFinancialPermissionException>(() => AdminFinancialGuard.EnsureAllowed(Roles.Admin, permissions));
        Assert.Contains(Permissions.MilkRecordsViewAll, ex.Message);
    }

    [Fact]
    public void AdminFinancialGuard_RejectsFinancialPermissionOnAnyAdminCapableRole_EvenWithAnotherName()
    {
        // "Admin" adı taşımayan ama kullanıcı/rol yönetimi iznini içeren rol de Admin niteliğindedir.
        Assert.Throws<AdminFinancialPermissionException>(() =>
            AdminFinancialGuard.EnsureAllowed("TeknikDestek", [Permissions.UsersRolesManage, Permissions.ReportsExportsCreate]));
        // Her mali izin tek tek reddedilir.
        Assert.All(PermissionCatalog.All.Where(p => p.IsFinancial), p =>
            Assert.Throws<AdminFinancialPermissionException>(() => AdminFinancialGuard.EnsureAllowed(Roles.Admin, [p.Name])));
    }

    [Fact]
    public void AdminFinancialGuard_AllowsFinancialPermissionOnNonAdminRoles()
    {
        AdminFinancialGuard.EnsureAllowed(Roles.Accounting, PermissionCatalog.DefaultRolePermissions[Roles.Accounting].ToList());
    }

    [Fact]
    public void EveryFailure_MapsToAProblemResponse()
    {
        foreach (var failure in Enum.GetValues<UserFailure>().Where(f => f != UserFailure.None))
        {
            Assert.NotNull(UserProblems.Problem(failure));
        }
    }
}
