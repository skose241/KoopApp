using System.Net;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Milk.Import;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Features.Pricing.Import;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class MilkImportTests(DatabaseFixture fixture) : MilkTestBase(fixture)
{
    private static readonly DateOnly Oct = new(2018, 10, 1);

    private static MilkWorkbookBuilder Sheet() => new();

    private async Task<MilkImportReport> PreviewAsync(HttpClient c, MilkWorkbookBuilder b)
        => await ReadAsync<MilkImportReport>(await PostMultipartAsync(c, "/api/milk/import/preview", b.Build()));

    private async Task<MilkImportReport> ApplyAsync(HttpClient c, MilkWorkbookBuilder b)
        => await ReadAsync<MilkImportReport>(await PostMultipartAsync(c, "/api/milk/import", b.Build()));

    [Fact]
    public async Task Preview_WritesNothing_Apply_WritesAsExcelSource_WithWorkerInNote()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var m1 = await NewMemberAsync();
        var m2 = await NewMemberAsync();
        var sheet = Sheet()
            .Add("01.10.2018", "Sabah", m1.Code, 54.1, "Uydurma Çalışan")
            .Add(new DateTime(2018, 10, 1), "Akşam", m1.Code, "15,5")
            .Add("02.10.2018", "Sabah", m2.Code, 20);

        var preview = await PreviewAsync(accounting, sheet);
        Assert.False(preview.Applied);
        Assert.Equal(new MilkImportSummary(3, 3, 0, 0, 0, 89.6m), preview.Summary);
        Assert.Equal(0, await CountRecordsAsync(m1.MemberId));

        var applied = await ApplyAsync(accounting, sheet);
        Assert.True(applied.Applied);
        Assert.Equal(2, await CountRecordsAsync(m1.MemberId));
        var stored = await WithDbAsync(db => db.MilkRecords.AsNoTracking().Where(r => r.MemberId == m1.MemberId && r.Shift == MilkShift.Morning).SingleAsync());
        Assert.Equal(MilkSource.Excel, stored.Source);
        Assert.Equal(54.1m, stored.QuantityKg);
        Assert.Equal(new DateOnly(2018, 10, 1), stored.Date);
        Assert.Contains("Uydurma Çalışan", stored.Note);
        Assert.NotNull(stored.EnteredByUserId); // yükleyen kullanıcı; Excel'deki çalışan adı yalnızca not olarak saklanır

        Assert.True(await WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == AuditActions.MilkImported)));
    }

    [Fact]
    public async Task ReUpload_SameValuesAreSkipped_DifferentValueIsAnError_AndNothingElseIsWritten()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var m1 = await NewMemberAsync();
        var m2 = await NewMemberAsync();
        await ApplyAsync(accounting, Sheet().Add("03.10.2018", "Sabah", m1.Code, 40));

        var same = await ApplyAsync(accounting, Sheet().Add("03.10.2018", "Sabah", m1.Code, 40).Add("03.10.2018", "Sabah", m2.Code, 10));
        Assert.True(same.Applied);
        Assert.Equal(MilkImportRowStatus.Unchanged, same.Rows[0].Status);
        Assert.Equal(MilkImportRowStatus.Create, same.Rows[1].Status);
        Assert.Equal(1, await CountRecordsAsync(m1.MemberId));

        var conflicting = await ApplyAsync(accounting, Sheet().Add("03.10.2018", "Sabah", m1.Code, 41).Add("04.10.2018", "Sabah", m2.Code, 10));
        Assert.False(conflicting.Applied); // hepsi ya da hiçbiri
        Assert.Equal(MilkImportRowStatus.Error, conflicting.Rows[0].Status);
        Assert.Equal(MilkImportRowStatus.Create, conflicting.Rows[1].Status);
        Assert.Equal(40m, await WithDbAsync(db => db.MilkRecords.Where(r => r.MemberId == m1.MemberId).Select(r => r.QuantityKg).SingleAsync()));
        Assert.Equal(1, await CountRecordsAsync(m2.MemberId)); // ikinci satır yazılmadı
    }

    [Fact]
    public async Task BadRows_AreReportedWithReasons_AndNoPersonalDataInTheReport()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var member = await NewMemberAsync();
        var inactive = await NewMemberAsync(active: false);
        var sheet = Sheet()
            .Add("05.10.2018", "Sabah", "BILINMEYEN" + RandomToken(), 10)    // 0 bilinmeyen üye
            .Add("05.10.2018", "Öğle", member.Code, 10)                       // 1 vardiya
            .Add("05.10.2018", "Sabah", member.Code, -3)                      // 2 miktar
            .Add("32.13.2018", "Sabah", member.Code, 3)                       // 3 tarih
            .Add(Today.AddDays(1).ToDateTime(TimeOnly.MinValue), "Sabah", member.Code, 3) // 4 gelecek
            .Add("05.10.2018", "Sabah", member.Code, 5)                       // 5 geçerli
            .Add("05.10.2018", "Sabah", member.Code, 5)                       // 6 dosyada tekrar, aynı değer
            .Add("05.10.2018", "Sabah", inactive.Code, 5);                    // 7 pasif üye: uyarı

        var report = await PreviewAsync(accounting, sheet);

        Assert.Equal(MilkImportRowStatus.Error, report.Rows[0].Status);
        Assert.Equal(MilkImportRowStatus.Error, report.Rows[1].Status);
        Assert.Equal(MilkImportRowStatus.Error, report.Rows[2].Status);
        Assert.Equal(MilkImportRowStatus.Error, report.Rows[3].Status);
        Assert.Equal(MilkImportRowStatus.Error, report.Rows[4].Status);
        Assert.Equal(MilkImportRowStatus.Create, report.Rows[5].Status);
        Assert.NotEqual(MilkImportRowStatus.Create, report.Rows[6].Status);
        Assert.All(report.Rows.Take(5), r => Assert.NotEmpty(r.Errors));
        Assert.Equal(MilkImportRowStatus.Create, report.Rows[7].Status);
        Assert.NotEmpty(report.Rows[7].Warnings);
        Assert.Equal(7, report.Rows[0].RowNumber - 5 + 7); // 5. Excel satırı = ilk veri satırı
    }

    [Fact]
    public async Task Import_RequiresBothImportAndEditAnyPermission_AdminAndOthersAreForbidden()
    {
        var member = await NewMemberAsync();
        var bytes = Sheet().Add("06.10.2018", "Sabah", member.Code, 9).Build();

        foreach (var role in new[] { Roles.Admin, Roles.Employee, Roles.Board, Roles.Farmer, Roles.Cashier })
        {
            var client = await ClientAsync(role);
            Assert.Equal(HttpStatusCode.Forbidden, (await PostMultipartAsync(client, "/api/milk/import/preview", bytes)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PostMultipartAsync(client, "/api/milk/import", bytes)).StatusCode);
        }

        var onlyImport = Fixture.CreateClient(await Fixture.CreateUserWithPermissionsAsync([Permissions.MembersRecordsImport]));
        Assert.Equal(HttpStatusCode.Forbidden, (await PostMultipartAsync(onlyImport, "/api/milk/import", bytes)).StatusCode);
        Assert.Equal(0, await CountRecordsAsync(member.MemberId));
    }

    [Fact]
    public async Task Import_RejectsNonXlsx_AndMissingSheetOrHeaders()
    {
        var accounting = await ClientAsync(Roles.Accounting);

        Assert.Equal(HttpStatusCode.BadRequest, (await PostMultipartAsync(accounting, "/api/milk/import", [1, 2, 3], "dosya.xlsx")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostMultipartAsync(accounting, "/api/milk/import", Sheet().Build(), "dosya.csv")).StatusCode);
        var noQuantity = new MilkWorkbookBuilder { Headers = ["Tarih", "Vardiya", "Üye Kodu"] };
        Assert.Equal(HttpStatusCode.BadRequest, (await PostMultipartAsync(accounting, "/api/milk/import", noQuantity.Build())).StatusCode);
    }

    [Fact]
    public async Task Import_IsBlockedByThePeriodLockSeam()
    {
        var member = await NewMemberAsync();
        var accounting = await CreatePersonAsync([Roles.Accounting]);
        var locked = Fixture.CreateClientWithServices(
            s => Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<IMilkPeriodLock>(s, _ => new AlwaysLocked()), accounting.UserId);

        var report = await ApplyAsync(locked, Sheet().Add("07.10.2018", "Sabah", member.Code, 9));

        Assert.False(report.Applied);
        Assert.Equal(MilkImportRowStatus.Error, report.Rows[0].Status);
        Assert.Equal(0, await CountRecordsAsync(member.MemberId));
    }

    private sealed class AlwaysLocked : IMilkPeriodLock
    {
        public Task<bool> IsLockedAsync(DateOnly date, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}

[Collection(DatabaseCollection.Name)]
public class PriceImportTests(DatabaseFixture fixture) : MilkTestBase(fixture)
{
    private async Task<PriceImportReport> PreviewAsync(HttpClient c, PriceWorkbookBuilder b)
        => await ReadAsync<PriceImportReport>(await PostMultipartAsync(c, "/api/prices/import/preview", b.Build()));

    private async Task<PriceImportReport> ApplyAsync(HttpClient c, PriceWorkbookBuilder b)
        => await ReadAsync<PriceImportReport>(await PostMultipartAsync(c, "/api/prices/import", b.Build()));

    [Fact]
    public async Task Preview_ShowsNewProductAndSupplier_WritesNothing_ThenApplyCreatesEverything()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var token = RandomToken();
        var name = $"Yem Kalemi {token} (50 kg Çuval)";
        var firm = $"Firma {token}";
        var sheet = new PriceWorkbookBuilder().AddCurrent(name, "Çuval Adedi", 640.5, firm, "01.11.2018");

        var preview = await PreviewAsync(accounting, sheet);
        Assert.False(preview.Applied);
        var row = Assert.Single(preview.Rows);
        Assert.Equal(PriceImportRowStatus.Create, row.Status);
        Assert.True(row.NewProduct);
        Assert.True(row.NewSupplier);
        Assert.Equal(640.5m, row.UnitPrice);
        Assert.Equal(new DateOnly(2018, 11, 1), row.EffectiveFrom);
        Assert.False(await WithDbAsync(db => db.Products.AnyAsync(p => p.Name == name)));

        var applied = await ApplyAsync(accounting, sheet);
        Assert.True(applied.Applied);
        var product = await WithDbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Name == name));
        Assert.Equal(ProductCategory.Feed, product.Category);
        Assert.Equal(ProductUnit.Bag, product.Unit);
        Assert.Equal(firm, await WithDbAsync(db => db.Suppliers.Where(x => x.Id == product.SupplierId).Select(x => x.Name).SingleAsync()));
        var price = await WithDbAsync(db => db.Prices.AsNoTracking().SingleAsync(p => p.ProductId == product.Id));
        Assert.Equal(640.5m, price.UnitPrice);
        Assert.Equal(new DateOnly(2018, 11, 1), price.EffectiveFrom);
        Assert.True(await WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == AuditActions.PricesImported)));
    }

    [Fact]
    public async Task ReUpload_SamePriceSkipped_DifferentPriceIsAnError_AndNothingIsOverwritten()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var name = $"Yem Kalemi {RandomToken()} (50 kg Çuval)";
        await ApplyAsync(accounting, new PriceWorkbookBuilder().AddCurrent(name, "Çuval Adedi", 600, null, "01.11.2018"));

        var same = await ApplyAsync(accounting, new PriceWorkbookBuilder().AddCurrent(name, "Çuval Adedi", 600, null, "01.11.2018"));
        Assert.True(same.Applied);
        Assert.Equal(PriceImportRowStatus.Unchanged, same.Rows[0].Status);
        Assert.False(same.Rows[0].NewProduct);

        var different = await ApplyAsync(accounting, new PriceWorkbookBuilder()
            .AddCurrent(name, "Çuval Adedi", 650, null, "01.11.2018")
            .AddCurrent(name, "Çuval Adedi", 700, null, "01.12.2018"));
        Assert.False(different.Applied);
        Assert.Equal(PriceImportRowStatus.Error, different.Rows[0].Status);
        Assert.Equal(PriceImportRowStatus.Create, different.Rows[1].Status);

        var prices = await WithDbAsync(db => db.Prices.AsNoTracking().Where(p => db.Products.Any(x => x.Id == p.ProductId && x.Name == name)).ToListAsync());
        Assert.Equal(600m, Assert.Single(prices).UnitPrice);
    }

    [Fact]
    public async Task MilkRow_MapsToTheFixedMilkProduct_AndHistoryMatrixCreatesOnePricePerMonth()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        await ResetMilkPricesAsync();
        var sheet = new PriceWorkbookBuilder { MonthHeaders = ["Ocak 2017", "Şubat 2017"] }
            .AddCurrent("Alınan Süt (Çiğ İnek Sütü)", "kg", 17.25, "Uydurma Süt Firması", "01.02.2017");
        sheet.AddHistory("Çiğ Süt (₺/kg)", 16.5, 17.25);

        var report = await ApplyAsync(accounting, sheet);

        Assert.True(report.Applied, string.Join("; ", report.Rows.SelectMany(r => r.Errors)));
        Assert.Equal(0, report.Summary.NewProducts);
        var prices = await WithDbAsync(db => db.Prices.AsNoTracking().Where(p => p.ProductId == WellKnownProducts.MilkId).OrderBy(p => p.EffectiveFrom).ToListAsync());
        Assert.Equal([(new DateOnly(2017, 1, 1), 16.5m), (new DateOnly(2017, 2, 1), 17.25m)], prices.Select(p => (p.EffectiveFrom, p.UnitPrice)));
        Assert.Equal(1, await WithDbAsync(db => db.Products.CountAsync(p => p.Category == ProductCategory.Milk)));
    }

    [Fact]
    public async Task UnknownUnitOrUnclassifiableName_IsAnErrorRow()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var sheet = new PriceWorkbookBuilder()
            .AddCurrent($"Yem Kalemi {RandomToken()}", "litre", 5, null, "01.11.2018")
            .AddCurrent($"Tanımsız Kalem {RandomToken()}", "Çuval Adedi", 5, null, "01.11.2018")
            .AddCurrent($"Yem Kalemi {RandomToken()}", "Çuval Adedi", -5, null, "01.11.2018");

        var report = await PreviewAsync(accounting, sheet);

        Assert.All(report.Rows, r => Assert.Equal(PriceImportRowStatus.Error, r.Status));
        Assert.All(report.Rows, r => Assert.NotEmpty(r.Errors));
        Assert.False((await ApplyAsync(accounting, sheet)).Applied);
    }

    [Fact]
    public async Task Import_RequiresImportAndManagePermissions_AdminBoardEmployeeAreForbidden()
    {
        var bytes = new PriceWorkbookBuilder().AddCurrent($"Yem Kalemi {RandomToken()}", "Çuval Adedi", 5, null, "01.11.2018").Build();

        foreach (var role in new[] { Roles.Admin, Roles.Board, Roles.Employee, Roles.Farmer, Roles.Cashier })
        {
            var client = await ClientAsync(role);
            Assert.Equal(HttpStatusCode.Forbidden, (await PostMultipartAsync(client, "/api/prices/import/preview", bytes)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PostMultipartAsync(client, "/api/prices/import", bytes)).StatusCode);
        }

        var onlyManage = Fixture.CreateClient(await Fixture.CreateUserWithPermissionsAsync([Permissions.ContractsPricesManage]));
        Assert.Equal(HttpStatusCode.Forbidden, (await PostMultipartAsync(onlyManage, "/api/prices/import", bytes)).StatusCode);
    }
}
