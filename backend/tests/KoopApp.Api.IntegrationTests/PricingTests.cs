using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KoopApp.Api.Authorization;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Features.Pricing.Prices;
using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KoopApp.Api.IntegrationTests;

[Collection(DatabaseCollection.Name)]
public class PricingTests(DatabaseFixture fixture) : MilkTestBase(fixture)
{
    private static readonly DateOnly D1 = new(2026, 1, 10);

    private async Task<ProductDto> CreateProductAsync(HttpClient accounting, ProductCategory category = ProductCategory.Feed, Guid? supplierId = null)
    {
        var response = await accounting.PostAsJsonAsync("/api/products",
            new CreateProductRequest("T" + RandomToken(), "Deneme Ürün " + RandomToken(), category, supplierId), Web);
        return await ReadAsync<ProductDto>(response, HttpStatusCode.Created);
    }

    private static Task<HttpResponseMessage> AddPriceAsync(HttpClient c, Guid productId, DateOnly from, decimal price)
        => c.PostAsJsonAsync($"/api/products/{productId}/prices", new AddPriceRequest(from, price), Web);

    // ---------- Ürün ----------

    [Fact]
    public async Task Products_EveryRoleCanList_AndMilkIsThereWithItsFixedIdentity()
    {
        foreach (var role in new[] { Roles.Farmer, Roles.Employee, Roles.Cashier, Roles.Accounting, Roles.Board, Roles.Admin })
        {
            var list = await ReadAsync<List<ProductDto>>(await (await ClientAsync(role)).GetAsync("/api/products"));
            var milk = Assert.Single(list, p => p.Category == ProductCategory.Milk);
            Assert.Equal(WellKnownProducts.MilkId, milk.Id);
            Assert.Equal(ProductUnit.Kg, milk.Unit);
        }
    }

    [Fact]
    public async Task CreateProduct_DerivesUnitFromCategory_UppercasesCode_AndRejectsDuplicates()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var code = "yem-" + RandomToken();

        var response = await accounting.PostAsJsonAsync("/api/products", new CreateProductRequest(code, "Buzağı Yemi", ProductCategory.Feed), Web);
        var created = await ReadAsync<ProductDto>(response, HttpStatusCode.Created);

        Assert.Equal(code.ToUpperInvariant(), created.Code);
        Assert.Equal(ProductUnit.Bag, created.Unit);
        Assert.True(created.IsActive);

        var duplicate = await accounting.PostAsJsonAsync("/api/products", new CreateProductRequest(code.ToUpperInvariant(), "Başka", ProductCategory.Feed), Web);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("product_code_in_use", (await ProblemOf(duplicate)).Code);
    }

    [Theory]
    [InlineData(ProductCategory.Feed, ProductUnit.Bag)]
    [InlineData(ProductCategory.Fertilizer, ProductUnit.Bag)]
    [InlineData(ProductCategory.Medicine, ProductUnit.Piece)]
    [InlineData(ProductCategory.Water, ProductUnit.Hour)]
    [InlineData(ProductCategory.Machine, ProductUnit.Hour)]
    public async Task CreateProduct_UnitFollowsTheCategory(ProductCategory category, ProductUnit unit)
        => Assert.Equal(unit, (await CreateProductAsync(await ClientAsync(Roles.Accounting), category)).Unit);

    [Fact]
    public async Task CreateProduct_MilkCategoryIsRejected_MilkIsSingle()
    {
        var accounting = await ClientAsync(Roles.Accounting);

        var response = await accounting.PostAsJsonAsync("/api/products", new CreateProductRequest("SUT2", "İkinci süt", ProductCategory.Milk), Web);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Database_RefusesASecondMilkProduct_EvenBypassingTheApi()
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.Products.Add(new Product { Code = "SUT-" + RandomToken(), Name = "Kaçak süt", Category = ProductCategory.Milk, Unit = ProductUnit.Kg });
            await db.SaveChangesAsync();
            return 0;
        }));
        Assert.IsType<PostgresException>(ex.InnerException);
    }

    [Fact]
    public async Task UpdateProduct_ChangesNameSupplierAndActive_ButNotMilkActivation()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var supplier = await ReadAsync<SupplierDto>(
            await accounting.PostAsJsonAsync("/api/suppliers", new SaveSupplierRequestDto("Firma " + RandomToken()), Web), HttpStatusCode.Created);
        var product = await CreateProductAsync(accounting);

        var updated = await ReadAsync<ProductDto>(await accounting.PutAsJsonAsync($"/api/products/{product.Id}",
            new UpdateProductRequest("Yeni Ad", false, supplier.Id), Web));
        Assert.Equal("Yeni Ad", updated.Name);
        Assert.False(updated.IsActive);
        Assert.Equal(supplier.Id, updated.SupplierId);
        Assert.Equal(supplier.Name, updated.SupplierName);

        // Pasif ürün: yöneticiye (includeInactive) görünür, diğerlerine görünmez.
        var forManager = await ReadAsync<List<ProductDto>>(await accounting.GetAsync("/api/products?includeInactive=true"));
        var forFarmer = await ReadAsync<List<ProductDto>>(await (await ClientAsync(Roles.Farmer)).GetAsync("/api/products?includeInactive=true"));
        Assert.Contains(forManager, p => p.Id == product.Id);
        Assert.DoesNotContain(forFarmer, p => p.Id == product.Id);

        var deactivateMilk = await accounting.PutAsJsonAsync($"/api/products/{WellKnownProducts.MilkId}",
            new UpdateProductRequest("Süt", false), Web);
        Assert.Equal(HttpStatusCode.Conflict, deactivateMilk.StatusCode);
        Assert.Equal("milk_product_fixed", (await ProblemOf(deactivateMilk)).Code);

        var renameMilk = await accounting.PutAsJsonAsync($"/api/products/{WellKnownProducts.MilkId}", new UpdateProductRequest("Çiğ Süt", true), Web);
        Assert.Equal(HttpStatusCode.OK, renameMilk.StatusCode);
        await accounting.PutAsJsonAsync($"/api/products/{WellKnownProducts.MilkId}", new UpdateProductRequest("Süt", true), Web);
    }

    // ---------- Fiyat ----------

    [Fact]
    public async Task AddPrice_NewRowEachTime_NeverOverwrites_AndFutureDatesAreAllowed()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        var future = Today.AddMonths(2);

        var first = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, D1, 640m), HttpStatusCode.Created);
        var second = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, D1.AddMonths(1), 650.5m), HttpStatusCode.Created);
        var later = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, future, 700m), HttpStatusCode.Created);

        Assert.NotEqual(first.Id, second.Id);
        var list = await ReadAsync<List<PriceDto>>(await accounting.GetAsync($"/api/products/{product.Id}/prices"));
        Assert.Equal(3, list.Count);
        Assert.Equal([later.Id, second.Id, first.Id], list.Select(p => p.Id)); // yeniden eskiye
        Assert.Equal(D1.AddMonths(1).AddDays(-1), list.Single(p => p.Id == first.Id).ValidUntil);
        Assert.Null(list.Single(p => p.Id == later.Id).ValidUntil);
        Assert.Equal(640m, list.Single(p => p.Id == first.Id).UnitPrice); // eski fiyat aynen duruyor
    }

    [Fact]
    public async Task AddPrice_SameProductAndDate_IsRejected_UntilTheOldOneIsCancelled()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        var price = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, D1, 100m), HttpStatusCode.Created);

        var duplicate = await AddPriceAsync(accounting, product.Id, D1, 120m);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("price_exists", (await ProblemOf(duplicate)).Code);

        var cancel = await accounting.PostAsJsonAsync($"/api/prices/{price.Id}/cancel", new CancelPriceRequest("Yanlış girildi"), Web);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        // İptalden sonra doğrusu aynı tarihe girilebilir (iptal edilenler tekillik kuralına dahil değildir).
        Assert.Equal(HttpStatusCode.Created, (await AddPriceAsync(accounting, product.Id, D1, 120m)).StatusCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1000000.01")]
    [InlineData("18.75501")]
    public async Task AddPrice_InvalidAmounts_Are400(string price)
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);

        var response = await AddPriceAsync(accounting, product.Id, D1, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddPrice_KeepsSubKurusPrecision()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);

        var price = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, D1, 18.7550m), HttpStatusCode.Created);

        Assert.Equal(18.7550m, price.UnitPrice);
        var stored = await WithDbAsync(db => db.Prices.AsNoTracking().SingleAsync(p => p.Id == price.Id));
        Assert.Equal(18.7550m, stored.UnitPrice);
    }

    [Fact]
    public async Task AddPrice_UnknownProduct_Is404()
        => Assert.Equal(HttpStatusCode.NotFound, (await AddPriceAsync(await ClientAsync(Roles.Accounting), Guid.NewGuid(), D1, 5m)).StatusCode);

    [Fact]
    public async Task CancelPrice_RequiresReason_Cancels_AndOnlyOnce()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        var price = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, D1, 100m), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.BadRequest, (await accounting.PostAsJsonAsync($"/api/prices/{price.Id}/cancel", new CancelPriceRequest("  "), Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await accounting.PostAsJsonAsync($"/api/prices/{price.Id}/cancel", new CancelPriceRequest("ab"), Web)).StatusCode);

        var cancelled = await ReadAsync<PriceDto>(await accounting.PostAsJsonAsync($"/api/prices/{price.Id}/cancel", new CancelPriceRequest("Yanlış tarih girildi"), Web));
        Assert.True(cancelled.IsCancelled);
        Assert.Equal("Yanlış tarih girildi", cancelled.CancelReason);
        Assert.NotNull(cancelled.CancelledAtUtc);

        var again = await accounting.PostAsJsonAsync($"/api/prices/{price.Id}/cancel", new CancelPriceRequest("tekrar"), Web);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("price_already_cancelled", (await ProblemOf(again)).Code);

        // Satır silinmedi: yalnızca iptal edildi.
        Assert.True(await WithDbAsync(db => db.Prices.AnyAsync(p => p.Id == price.Id && p.CancelledAtUtc != null)));
    }

    [Fact]
    public async Task PriceHistory_CancelledAppearsAsCancelled_ButCancelReasonIsHiddenFromNonManagers()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        var price = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, D1, 100m), HttpStatusCode.Created);
        await accounting.PostAsJsonAsync($"/api/prices/{price.Id}/cancel", new CancelPriceRequest("Gizli gerekçe"), Web);

        var seenByManager = await ReadAsync<List<PriceDto>>(await accounting.GetAsync($"/api/products/{product.Id}/prices?includeCancelled=true"));
        var seenByFarmer = await ReadAsync<List<PriceDto>>(await (await ClientAsync(Roles.Farmer)).GetAsync($"/api/products/{product.Id}/prices?includeCancelled=true"));
        var defaultView = await ReadAsync<List<PriceDto>>(await accounting.GetAsync($"/api/products/{product.Id}/prices"));

        Assert.True(Assert.Single(seenByManager).IsCancelled);
        Assert.Equal("Gizli gerekçe", seenByManager[0].CancelReason);
        Assert.NotNull(seenByManager[0].CancelledByUserId);
        Assert.True(Assert.Single(seenByFarmer).IsCancelled);
        Assert.Null(seenByFarmer[0].CancelReason);
        Assert.Null(seenByFarmer[0].CancelledByUserId);
        Assert.Empty(defaultView); // varsayılan: iptal edilenler gösterilmez
    }

    [Fact]
    public async Task GetPriceAt_UsesTheLatestStartOnOrBeforeTheDate_IgnoringFutureAndCancelled()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        await AddPriceAsync(accounting, product.Id, new DateOnly(2026, 1, 1), 10m);
        var p2 = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, new DateOnly(2026, 2, 1), 20m), HttpStatusCode.Created);
        await AddPriceAsync(accounting, product.Id, new DateOnly(2026, 3, 1), 30m);
        var farmer = await ClientAsync(Roles.Farmer);

        async Task<PriceAtDto> At(string date) => await ReadAsync<PriceAtDto>(await farmer.GetAsync($"/api/products/{product.Id}/prices/at?date={date}"));

        Assert.Null((await At("2025-12-31")).UnitPrice); // ilk fiyattan önce: "fiyat tanımlı değil"
        Assert.Equal(10m, (await At("2026-01-01")).UnitPrice);
        Assert.Equal(20m, (await At("2026-02-28")).UnitPrice);
        Assert.Equal(30m, (await At("2026-03-01")).UnitPrice);

        await accounting.PostAsJsonAsync($"/api/prices/{p2.Id}/cancel", new CancelPriceRequest("iptal"), Web);
        var afterCancel = await At("2026-02-28");
        Assert.Equal(10m, afterCancel.UnitPrice); // iptal edilen fiyat hesaplarda kullanılmaz
        Assert.Equal(new DateOnly(2026, 1, 1), afterCancel.EffectiveFrom);
    }

    [Fact]
    public async Task PriceHistory_ForTheChart_StartsWithThePriceInForceAtFrom()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        await AddPriceAsync(accounting, product.Id, new DateOnly(2026, 1, 1), 10m);
        await AddPriceAsync(accounting, product.Id, new DateOnly(2026, 4, 1), 20m);
        await AddPriceAsync(accounting, product.Id, new DateOnly(2026, 8, 1), 30m);

        var history = await ReadAsync<PriceHistoryDto>(await (await ClientAsync(Roles.Farmer))
            .GetAsync($"/api/products/{product.Id}/price-history?from=2026-03-01&to=2026-06-30"));

        Assert.Equal([(new DateOnly(2026, 1, 1), 10m), (new DateOnly(2026, 4, 1), 20m)], history.Points.Select(p => (p.EffectiveFrom, p.UnitPrice)));
        Assert.Equal(ProductUnit.Bag, history.Unit);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await accounting.GetAsync($"/api/products/{product.Id}/price-history?from=2026-06-01&to=2026-03-01")).StatusCode);
    }

    [Fact]
    public async Task ProductList_ShowsTheCurrentPrice_NotTheFutureOne()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        await AddPriceAsync(accounting, product.Id, Today.AddDays(-30), 50m);
        await AddPriceAsync(accounting, product.Id, Today.AddDays(30), 60m);

        var listed = (await ReadAsync<List<ProductDto>>(await accounting.GetAsync("/api/products"))).Single(p => p.Id == product.Id);

        Assert.Equal(50m, listed.CurrentUnitPrice);
        Assert.Equal(Today.AddDays(-30), listed.CurrentPriceEffectiveFrom);
    }

    [Fact]
    public async Task Database_AllowsOnlyOneActivePricePerProductAndDate()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var product = await CreateProductAsync(accounting);
        await AddPriceAsync(accounting, product.Id, D1, 5m);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.Prices.Add(new Price { ProductId = product.Id, EffectiveFrom = D1, UnitPrice = 6m });
            await db.SaveChangesAsync();
            return 0;
        }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)ex.InnerException!).SqlState);
    }

    // ---------- Audit ----------

    [Fact]
    public async Task Price_AddAndCancel_AreAudited_AsFinancial_WithTheActor()
    {
        var person = await CreatePersonAsync([Roles.Accounting]);
        var accounting = ClientOf(person);
        var product = await CreateProductAsync(accounting);
        var price = await ReadAsync<PriceDto>(await AddPriceAsync(accounting, product.Id, D1, 77m), HttpStatusCode.Created);
        await accounting.PostAsJsonAsync($"/api/prices/{price.Id}/cancel", new CancelPriceRequest("Hatalı giriş"), Web);

        var logs = await WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.EntityType == nameof(Price) && a.EntityId == price.Id.ToString())
            .OrderBy(a => a.OccurredAtUtc).ToListAsync());

        Assert.Equal([AuditActions.Created, AuditActions.Updated], logs.Select(l => l.Action));
        Assert.All(logs, l =>
        {
            Assert.Equal(AuditCategory.Financial, l.Category);
            Assert.Equal(person.UserId, l.ActorUserId);
        });
        Assert.Contains("Hatalı giriş", logs[1].NewValues);
        Assert.DoesNotContain("UnitPrice", logs[1].OldValues!); // iptalde fiyat değeri değişmez; yalnızca iptal alanları yazılır
    }

    // ---------- Firma / sözleşme ----------

    private sealed record SaveSupplierRequestDto(string Name, DateOnly? ContractStart = null, DateOnly? ContractEnd = null, string? Note = null);

    [Fact]
    public async Task Supplier_Crud_AndDeleteIsBlockedWhileProductsUseIt()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var name = "Firma " + RandomToken();

        var created = await ReadAsync<SupplierDto>(await accounting.PostAsJsonAsync("/api/suppliers",
            new SaveSupplierRequestDto(name, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), "Not"), Web), HttpStatusCode.Created);
        Assert.Equal("Not", created.Note);

        var updated = await ReadAsync<SupplierDto>(await accounting.PutAsJsonAsync($"/api/suppliers/{created.Id}",
            new SaveSupplierRequestDto(name + " Ltd.", new DateOnly(2026, 1, 1), null, null), Web));
        Assert.Equal(name + " Ltd.", updated.Name);
        Assert.Null(updated.ContractEnd);

        Assert.Contains(await ReadAsync<List<SupplierDto>>(await accounting.GetAsync("/api/suppliers")), s => s.Id == created.Id);

        var product = await CreateProductAsync(accounting, supplierId: created.Id);
        var blocked = await accounting.DeleteAsync($"/api/suppliers/{created.Id}");
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("supplier_in_use", (await ProblemOf(blocked)).Code);

        await accounting.PutAsJsonAsync($"/api/products/{product.Id}", new UpdateProductRequest(product.Name, true, null), Web);
        Assert.Equal(HttpStatusCode.NoContent, (await accounting.DeleteAsync($"/api/suppliers/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await accounting.DeleteAsync($"/api/suppliers/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task Supplier_Validation_NameUniqueAndContractOrder()
    {
        var accounting = await ClientAsync(Roles.Accounting);
        var name = "Firma " + RandomToken();
        await accounting.PostAsJsonAsync("/api/suppliers", new SaveSupplierRequestDto(name), Web);

        var duplicate = await accounting.PostAsJsonAsync("/api/suppliers", new SaveSupplierRequestDto(name.ToUpperInvariant()), Web);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("supplier_name_in_use", (await ProblemOf(duplicate)).Code);

        var reversed = await accounting.PostAsJsonAsync("/api/suppliers",
            new SaveSupplierRequestDto("Firma " + RandomToken(), new DateOnly(2026, 5, 1), new DateOnly(2026, 4, 1)), Web);
        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await accounting.PostAsJsonAsync("/api/suppliers", new SaveSupplierRequestDto(""), Web)).StatusCode);
    }
}
