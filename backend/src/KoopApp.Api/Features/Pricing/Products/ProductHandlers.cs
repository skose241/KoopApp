using FluentValidation;
using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Pricing.Products;

// ---------- Liste ----------

/// <param name="IncludeInactive">Yalnızca fiyat girme izni olanlar için geçerlidir; diğerlerine pasif ürünler hiç gösterilmez.</param>
public sealed record ListProductsQuery(bool IncludeInactive);

internal sealed class ListProductsHandler(KoopAppDbContext db, ICurrentUser user, TimeProvider time)
    : IQueryHandler<ListProductsQuery, IReadOnlyList<ProductDto>>
{
    public async Task<IReadOnlyList<ProductDto>> HandleAsync(ListProductsQuery query, CancellationToken cancellationToken)
    {
        var includeInactive = query.IncludeInactive && await PricingSupport.CanSeeDetailsAsync(user, cancellationToken);
        var today = PricingSupport.Today(time);

        var products = await db.Products.AsNoTracking()
            .Where(p => includeInactive || p.IsActive)
            .OrderBy(p => p.Category).ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);
        var supplierNames = await db.Suppliers.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        // Güncel fiyat = bugün için geçerli, iptal edilmemiş en yeni başlangıçlı fiyat (ileri tarihliler henüz geçerli değildir).
        var latest = (await db.Prices.AsNoTracking()
                .Where(p => p.CancelledAtUtc == null && p.EffectiveFrom <= today)
                .Select(p => new { p.ProductId, p.EffectiveFrom, p.UnitPrice })
                .ToListAsync(cancellationToken))
            .GroupBy(p => p.ProductId)
            .ToDictionary(g => g.Key, g => g.MaxBy(p => p.EffectiveFrom)!);

        return products.Select(p =>
        {
            latest.TryGetValue(p.Id, out var price);
            return new ProductDto(p.Id, p.Code, p.Name, p.Category, p.Unit, p.SupplierId,
                p.SupplierId is { } sid && supplierNames.TryGetValue(sid, out var n) ? n : null,
                p.IsActive, price?.UnitPrice, price?.EffectiveFrom);
        }).ToList();
    }
}

// ---------- Ekle ----------

/// <summary>Birim istekte yok: kategoriden türetilir (süt kg, yem/gübre çuval, ilaç adet, su/makine saat).</summary>
public sealed record CreateProductCommand(string Code, string Name, ProductCategory Category, Guid? SupplierId);

public sealed class CreateProductValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("Ürün kodu gerekli.")
            .Matches("^[A-Za-z0-9][A-Za-z0-9-]{1,31}$").WithMessage("Ürün kodu 2-32 karakter olmalı; harf, rakam ve tire içerebilir (ör. YEM-001).");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ürün adı gerekli.").MaximumLength(200).WithMessage("Ürün adı en fazla 200 karakter olabilir.");
        RuleFor(x => x.Category).IsInEnum().WithMessage("Kategori geçersiz.")
            .NotEqual(ProductCategory.Milk).WithMessage("Süt sistemde tek ve sabit bir üründür; yeni süt ürünü eklenemez.");
    }
}

internal sealed class CreateProductHandler(KoopAppDbContext db, TimeProvider time)
    : ICommandHandler<CreateProductCommand, Outcome<ProductDto>>
{
    public async Task<Outcome<ProductDto>> HandleAsync(CreateProductCommand command, CancellationToken cancellationToken)
    {
        var code = command.Code.Trim().ToUpperInvariant();
        string? supplierName = null;
        if (command.SupplierId is { } supplierId)
        {
            supplierName = await db.Suppliers.Where(s => s.Id == supplierId).Select(s => s.Name).SingleOrDefaultAsync(cancellationToken);
            if (supplierName is null)
            {
                return Outcome<ProductDto>.Fail(ApiFailure.NotFound("Firma bulunamadı."));
            }
        }

        if (await db.Products.AnyAsync(p => p.Code == code, cancellationToken))
        {
            return Outcome<ProductDto>.Fail(CodeInUse());
        }

        var product = new Product
        {
            Code = code,
            Name = command.Name.Trim(),
            Category = command.Category,
            Unit = ProductRules.UnitOf(command.Category),
            SupplierId = command.SupplierId,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
        };
        db.Products.Add(product);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Outcome<ProductDto>.Fail(CodeInUse());
        }

        return Outcome<ProductDto>.Ok(new ProductDto(product.Id, product.Code, product.Name, product.Category, product.Unit,
            product.SupplierId, supplierName, product.IsActive, null, null));
    }

    private static ApiFailure CodeInUse() => ApiFailure.Conflict("Bu ürün kodu başka bir üründe kullanılıyor.", ApiErrorCodes.ProductCodeInUse);
}

// ---------- Düzenle ----------

/// <summary>Kod, kategori ve birim sonradan değiştirilemez (geçmiş fiyatların anlamı bozulmasın).</summary>
public sealed record UpdateProductCommand(Guid Id, string Name, Guid? SupplierId, bool IsActive);

public sealed class UpdateProductValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ürün adı gerekli.").MaximumLength(200).WithMessage("Ürün adı en fazla 200 karakter olabilir.");
    }
}

internal sealed class UpdateProductHandler(KoopAppDbContext db)
    : ICommandHandler<UpdateProductCommand, Outcome<ProductDto>>
{
    public async Task<Outcome<ProductDto>> HandleAsync(UpdateProductCommand command, CancellationToken cancellationToken)
    {
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == command.Id, cancellationToken);
        if (product is null)
        {
            return Outcome<ProductDto>.Fail(ApiFailure.NotFound("Ürün bulunamadı."));
        }

        // Süt silinemez ve pasifleştirilemez (belge §1): hakediş ve çiftçi ekranları sütün hep var olduğunu varsayar.
        if (product.Id == WellKnownProducts.MilkId && !command.IsActive)
        {
            return Outcome<ProductDto>.Fail(ApiFailure.Conflict("Süt sabit bir üründür; pasifleştirilemez.", ApiErrorCodes.MilkProductFixed));
        }

        string? supplierName = null;
        if (command.SupplierId is { } supplierId)
        {
            supplierName = await db.Suppliers.Where(s => s.Id == supplierId).Select(s => s.Name).SingleOrDefaultAsync(cancellationToken);
            if (supplierName is null)
            {
                return Outcome<ProductDto>.Fail(ApiFailure.NotFound("Firma bulunamadı."));
            }
        }

        product.Name = command.Name.Trim();
        product.SupplierId = command.SupplierId;
        product.IsActive = command.IsActive;
        await db.SaveChangesAsync(cancellationToken);

        return Outcome<ProductDto>.Ok(new ProductDto(product.Id, product.Code, product.Name, product.Category, product.Unit,
            product.SupplierId, supplierName, product.IsActive, null, null));
    }
}
