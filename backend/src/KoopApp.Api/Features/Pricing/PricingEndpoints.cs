using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Pricing.Import;
using KoopApp.Api.Features.Pricing.Prices;
using KoopApp.Api.Features.Pricing.Products;
using KoopApp.Api.Features.Pricing.Suppliers;

namespace KoopApp.Api.Features.Pricing;

public sealed record CreateProductRequest(string Code, string Name, ProductCategory Category, Guid? SupplierId = null);

public sealed record UpdateProductRequest(string Name, bool IsActive, Guid? SupplierId = null);

public sealed record AddPriceRequest(DateOnly EffectiveFrom, decimal UnitPrice);

public sealed record CancelPriceRequest(string Reason);

public static class PricingEndpoints
{
    public static IEndpointRouteBuilder MapPricingEndpoints(this IEndpointRouteBuilder app)
    {
        var products = app.MapGroup("/api/products").WithTags("Pricing");

        // --- Görüntüleme: Prices.Current.View (her rol) ---
        products.MapGet("/", async (
                IQueryHandler<ListProductsQuery, IReadOnlyList<ProductDto>> handler, CancellationToken ct, bool includeInactive = false) =>
                TypedResults.Ok(await handler.HandleAsync(new ListProductsQuery(includeInactive), ct)))
            .WithName("ListProducts")
            .WithSummary("Ürün listesi + bugün geçerli fiyat. Pasif ürünler yalnızca fiyat girme izni olana (includeInactive=true) gösterilir.")
            .Produces<IReadOnlyList<ProductDto>>()
            .RequirePermission(Permissions.PricesCurrentView);

        products.MapGet("/{id:guid}/prices", async (
                Guid id, IQueryHandler<ListProductPricesQuery, Outcome<IReadOnlyList<PriceDto>>> handler, CancellationToken ct, bool includeCancelled = false) =>
                (await handler.HandleAsync(new ListProductPricesQuery(id, includeCancelled), ct)).ToHttp(Results.Ok))
            .WithName("ListProductPrices")
            .WithSummary("Ürünün fiyat geçmişi (yeniden eskiye). İptal gerekçesi ve işlemi yapan kişi yalnızca fiyat girme izni olana gelir.")
            .Produces<IReadOnlyList<PriceDto>>().Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.PricesCurrentView);

        products.MapGet("/{id:guid}/prices/at", async (
                Guid id, DateOnly? date, IQueryHandler<GetPriceAtQuery, Outcome<PriceAtDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetPriceAtQuery(id, date), ct)).ToHttp(Results.Ok))
            .WithName("GetPriceAt")
            .WithSummary("Belirli tarihte geçerli fiyat (date verilmezse bugün). Fiyat tanımlı değilse unitPrice null döner.")
            .Produces<PriceAtDto>().Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.PricesCurrentView);

        products.MapGet("/{id:guid}/price-history", async (
                Guid id, DateOnly from, DateOnly to, IQueryHandler<GetPriceHistoryQuery, Outcome<PriceHistoryDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetPriceHistoryQuery(id, from, to), ct)).ToHttp(Results.Ok))
            .WithName("GetPriceHistory")
            .WithSummary("Grafik için tarih aralıklı fiyat serisi (aralık başındaki geçerli fiyat dahil; iptal edilenler hariç).")
            .Produces<PriceHistoryDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.PricesCurrentView);

        // --- Girme/düzenleme: Contracts.Prices.Manage (Muhasebe) ---
        products.MapPost("/", async (
                CreateProductRequest r, ICommandHandler<CreateProductCommand, Outcome<ProductDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new CreateProductCommand(r.Code, r.Name, r.Category, r.SupplierId), ct))
                    .ToHttp(p => Results.Created($"/api/products/{p.Id}", p)))
            .WithName("CreateProduct")
            .WithSummary("Ürün ekle. Birim kategoriden türetilir; süt ürünü eklenemez (sistemde tek ve sabit).")
            .Produces<ProductDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.ContractsPricesManage);

        products.MapPut("/{id:guid}", async (
                Guid id, UpdateProductRequest r, ICommandHandler<UpdateProductCommand, Outcome<ProductDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new UpdateProductCommand(id, r.Name, r.SupplierId, r.IsActive), ct)).ToHttp(Results.Ok))
            .WithName("UpdateProduct")
            .WithSummary("Ürün adı, firması ve aktif/pasif durumunu düzenle (kod, kategori, birim değişmez). Süt pasifleştirilemez.")
            .Produces<ProductDto>().Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.ContractsPricesManage);

        products.MapPost("/{id:guid}/prices", async (
                Guid id, AddPriceRequest r, ICommandHandler<AddPriceCommand, Outcome<PriceDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new AddPriceCommand(id, r.EffectiveFrom, r.UnitPrice), ct))
                    .ToHttp(p => Results.Created($"/api/products/{id}/prices", p)))
            .WithName("AddPrice")
            .WithSummary("Fiyat ekle (yeni satır; üzerine yazılmaz). İleri tarih serbest. Aynı ürün+tarih için geçerli fiyat varsa 409 price_exists.")
            .Produces<PriceDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.ContractsPricesManage);

        app.MapPost("/api/prices/{id:guid}/cancel", async (
                Guid id, CancelPriceRequest r, ICommandHandler<CancelPriceCommand, Outcome<PriceDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new CancelPriceCommand(id, r.Reason), ct)).ToHttp(Results.Ok))
            .WithTags("Pricing")
            .WithName("CancelPrice")
            .WithSummary("Yanlış girilen fiyatı gerekçeyle iptal et (satır silinmez; hesaplarda kullanılmaz). Gerekçe zorunlu.")
            .Produces<PriceDto>().Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.ContractsPricesManage);

        // --- Excel'den fiyat geçmişi (Sozlesme_ve_Fiyatlar): önizleme -> uygula. Muhasebe'nin içe aktarma izni VE fiyat girme izni gerekir
        // (iki politika birlikte aranır): fiyat yazan içe aktarma, fiyat girme yetkisinin dolaylı yolu olmasın. ---
        app.MapPost("/api/prices/import/preview", async (
                IFormFile file, IQueryHandler<PreviewPriceImportQuery, PriceImportReport> handler, CancellationToken ct) =>
            {
                await using var stream = file.OpenReadStream();
                return Results.Ok(await handler.HandleAsync(new PreviewPriceImportQuery(stream, file.FileName, file.Length), ct));
            })
            .WithTags("Pricing").WithName("PreviewPriceImport")
            .WithSummary("Fiyat Excel'i önizleme: hiçbir şey yazmaz; satır satır Create/Unchanged/Error, 'yeni ürün oluşturulacak' bayrağı, hata/uyarılar.")
            .Produces<PriceImportReport>().Produces(StatusCodes.Status400BadRequest)
            .DisableAntiforgery() // Çerez değil Bearer token kullanılır: CSRF riski yok.
            .RequirePermission(Permissions.MembersRecordsImport)
            .RequirePermission(Permissions.ContractsPricesManage);

        app.MapPost("/api/prices/import", async (
                IFormFile file, ICommandHandler<ImportPricesCommand, PriceImportReport> handler, CancellationToken ct) =>
            {
                await using var stream = file.OpenReadStream();
                return Results.Ok(await handler.HandleAsync(new ImportPricesCommand(stream, file.FileName, file.Length), ct));
            })
            .WithTags("Pricing").WithName("ImportPrices")
            .WithSummary("Fiyat Excel'ini uygula. Tek satırda bile hata varsa hiçbir şey yazılmaz (200 + applied=false). Tekrar yüklenebilir: aynı değer atlanır, farklı değer hata.")
            .Produces<PriceImportReport>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status409Conflict)
            .DisableAntiforgery()
            .RequirePermission(Permissions.MembersRecordsImport)
            .RequirePermission(Permissions.ContractsPricesManage);

        // --- Firma / sözleşme: yalnızca Contracts.Prices.Manage ---
        // Not: sözleşme notları ticari bilgidir; "yalnızca görüntüleme" için matriste ayrı bir izin yok (bkz. rapor, açık konular).
        var suppliers = app.MapGroup("/api/suppliers").WithTags("Pricing");

        suppliers.MapGet("/", async (IQueryHandler<ListSuppliersQuery, IReadOnlyList<SupplierDto>> handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.HandleAsync(new ListSuppliersQuery(), ct)))
            .WithName("ListSuppliers").WithSummary("Firma/sözleşme listesi.")
            .Produces<IReadOnlyList<SupplierDto>>()
            .RequirePermission(Permissions.ContractsPricesManage);

        suppliers.MapPost("/", async (
                SaveSupplierRequest r, ICommandHandler<CreateSupplierCommand, Outcome<SupplierDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new CreateSupplierCommand(r.Name, r.ContractStart, r.ContractEnd, r.Note), ct))
                    .ToHttp(s => Results.Created($"/api/suppliers/{s.Id}", s)))
            .WithName("CreateSupplier").WithSummary("Firma/sözleşme ekle.")
            .Produces<SupplierDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.ContractsPricesManage);

        suppliers.MapPut("/{id:guid}", async (
                Guid id, SaveSupplierRequest r, ICommandHandler<UpdateSupplierCommand, Outcome<SupplierDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new UpdateSupplierCommand(id, r.Name, r.ContractStart, r.ContractEnd, r.Note), ct)).ToHttp(Results.Ok))
            .WithName("UpdateSupplier").WithSummary("Firma/sözleşme düzenle.")
            .Produces<SupplierDto>().Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.ContractsPricesManage);

        suppliers.MapDelete("/{id:guid}", async (
                Guid id, ICommandHandler<DeleteSupplierCommand, Outcome<bool>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new DeleteSupplierCommand(id), ct)).ToHttp(_ => Results.NoContent()))
            .WithName("DeleteSupplier").WithSummary("Firmayı sil (hiçbir ürüne bağlı değilse; aksi halde 409 supplier_in_use).")
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.ContractsPricesManage);

        return app;
    }
}
