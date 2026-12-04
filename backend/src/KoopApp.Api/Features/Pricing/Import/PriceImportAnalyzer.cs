using System.Text.RegularExpressions;
using KoopApp.Api.Features.Imports;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Pricing.Import;

/// <summary>Bir fiyat satırının hedef ürünü: var olan ya da bu içe aktarmayla oluşturulacak yeni ürün.</summary>
internal sealed class ProductPlan
{
    public required Product Entity { get; init; }
    public bool IsNew { get; init; }

    /// <summary>Dosyada bu ürün için görülen adlar (geçmiş tablosundaki etiket eşleştirmesinde kullanılır).</summary>
    public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

    /// <summary>Var olan ürünün firması boşsa ve dosyada firma varsa atanacak firma (yalnızca boşluk doldurulur; dolu firma değişmez).</summary>
    public Guid? SupplierToAssign { get; set; }

    /// <summary>Bu ürünün firması bu içe aktarmayla oluşturuluyor mu (önizlemede "yeni firma" göstermek için).</summary>
    public bool SupplierIsNew { get; set; }
}

internal sealed class PlannedPrice
{
    public required int RowNumber { get; init; }
    public required string Section { get; init; }
    public string? ProductName { get; init; }
    public ProductPlan? Product { get; set; }
    public DateOnly? Date { get; set; }
    public decimal? UnitPrice { get; set; }
    public PriceImportRowStatus Status { get; set; }
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
}

internal sealed class PriceImportPlan(List<PlannedPrice> rows, List<ProductPlan> products, List<Supplier> newSuppliers)
{
    public IReadOnlyList<PlannedPrice> Rows { get; } = rows;
    public IReadOnlyList<ProductPlan> UsedProducts { get; } = products;
    public IReadOnlyList<Supplier> NewSuppliers { get; } = newSuppliers;
    public bool HasErrors => Rows.Any(r => r.Status == PriceImportRowStatus.Error);

    public PriceImportSummary Summary() => new(
        Rows.Count,
        Rows.Count(r => r.Status == PriceImportRowStatus.Create),
        Rows.Count(r => r.Status == PriceImportRowStatus.Unchanged),
        Rows.Count(r => r.Status == PriceImportRowStatus.Error),
        UsedProducts.Count(p => p.IsNew),
        NewSuppliers.Count,
        Rows.Sum(r => r.Warnings.Count));

    public PriceImportReport ToReport(bool applied) => new(
        applied,
        Summary(),
        Rows.Select(r => new PriceImportRowResult(
                r.RowNumber, r.Section, r.Product?.Entity.Name ?? r.ProductName, r.Product?.Entity.Code, r.Date, r.UnitPrice, r.Status,
                r.Product?.IsNew ?? false, r.Product?.SupplierIsNew ?? false, r.Errors, r.Warnings))
            .ToList());
}

/// <summary>
/// Fiyat Excel'ini okuyup doğrular, veritabanıyla karşılaştırarak her fiyat için Create/Unchanged/Error kararını verir.
/// HİÇBİR ŞEY YAZMAZ: önizleme ve gerçek içe aktarma aynı analizi kullanır ("önizlemede gördüğün = yazılan").
/// </summary>
// Tekrar yüklenebilirlik (belge §5): aynı ürün + tarih + AYNI fiyat atlanır; FARKLI fiyat hata olur (üzerine yazma yok, önce iptal gerekir).
internal sealed partial class PriceImportAnalyzer(KoopAppDbContext db, TimeProvider time)
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]{1,31}$")]
    private static partial Regex CodePattern();

    public async Task<PriceImportPlan> AnalyzeAsync(Stream content, CancellationToken cancellationToken)
    {
        var sheet = PriceSheetReader.Read(content);

        var dbProducts = await db.Products.AsNoTracking().ToListAsync(cancellationToken);
        var dbSuppliers = await db.Suppliers.AsNoTracking().ToListAsync(cancellationToken);
        var activePrices = (await db.Prices.AsNoTracking().Where(p => p.CancelledAtUtc == null)
                .Select(p => new { p.ProductId, p.EffectiveFrom, p.UnitPrice }).ToListAsync(cancellationToken))
            .ToDictionary(p => (p.ProductId, p.EffectiveFrom), p => p.UnitPrice);

        var supplierByName = dbSuppliers.ToDictionary(s => s.Name.ToLowerInvariant(), s => s);
        var supplierNameById = dbSuppliers.ToDictionary(s => s.Id, s => s.Name);
        var newSuppliers = new List<Supplier>();

        var plans = new Dictionary<Guid, ProductPlan>(); // ürün kimliği -> plan (var olan ve yeni)
        ProductPlan PlanOf(Product product, bool isNew)
        {
            if (!plans.TryGetValue(product.Id, out var plan))
            {
                plan = plans[product.Id] = new ProductPlan { Entity = product, IsNew = isNew };
                plan.Names.Add(product.Name);
            }

            return plan;
        }

        var existingByNameKey = dbProducts.GroupBy(p => ExcelSupport.Key(p.Name)).ToDictionary(g => g.Key, g => g.First());
        var existingByCode = dbProducts.ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);
        var newByNameKey = new Dictionary<string, ProductPlan>();
        var usedCodes = dbProducts.Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = new List<PlannedPrice>();
        var nowUtc = time.GetUtcNow().UtcDateTime;

        // ---------- 1) Güncel fiyat tablosu ----------
        foreach (var raw in sheet.Current)
        {
            var row = new PlannedPrice { RowNumber = raw.RowNumber, Section = "Current", ProductName = string.IsNullOrWhiteSpace(raw.Name) ? null : raw.Name.Trim() };
            rows.Add(row);

            ProductPlan? plan = null;
            if (row.ProductName is null)
            {
                row.Errors.Add("Ürün adı boş.");
            }
            else if (row.ProductName.Length > 200)
            {
                row.Errors.Add("Ürün adı en fazla 200 karakter olabilir.");
            }
            else
            {
                plan = ResolveCurrentProduct(raw, row, dbProducts, existingByNameKey, existingByCode, newByNameKey, usedCodes, PlanOf, nowUtc);
            }

            row.Product = plan;

            // Firma: var olan firmaya eşle ya da yenisini planla; ürüne bağla.
            if (plan is not null && raw.Firm.Trim().Length > 0)
            {
                ApplySupplier(raw.Firm.Trim(), row, plan, supplierByName, supplierNameById, newSuppliers, nowUtc);
            }

            // Fiyat ve tarih.
            if (!ExcelSupport.TryParseAmount(raw.Price, out var price))
            {
                row.Errors.Add("Birim fiyat geçersiz (yalnızca rakam ve en fazla bir ondalık ayırıcı; binlik ayırıcı kabul edilmez).");
            }
            else
            {
                row.UnitPrice = price;
                ValidatePrice(price, row);
            }

            if (!ExcelSupport.TryParseDate(raw.Start, out var date))
            {
                row.Errors.Add("Geçerlilik başlangıcı geçersiz (beklenen biçim: 01.11.2026).");
            }
            else
            {
                row.Date = date;
            }
        }

        // ---------- 2) Geçmiş (aylık) tablosu ----------
        // Eşleştirme adayları: veritabanındaki tüm ürünler + dosyada oluşturulacak yeniler; adları = kendi adı + dosyada görülen adlar.
        foreach (var product in dbProducts)
        {
            PlanOf(product, isNew: false);
        }

        foreach (var raw in sheet.History)
        {
            var label = raw.Label.Trim();
            ProductPlan? plan = null;
            string? labelError = null;
            if (label.Length == 0)
            {
                labelError = "Ürün adı boş.";
            }
            else
            {
                var candidates = plans.Values.Select(p => new ProductLabelMatcher<ProductPlan>.Candidate(p, p.Names)).ToList();
                var match = ProductLabelMatcher<ProductPlan>.Match(label, candidates);
                plan = match.Match;
                labelError = match.Error;

                // Birim ipucu ("(₺/kg)") ürünün biriminden farklıysa yanlış ürüne eşleşmiş olabilir: hata.
                if (plan is not null && PriceImportInference.UnitHint(label) is { } hint && hint != plan.Entity.Unit)
                {
                    labelError = $"'{label}' etiketindeki birim, eşleşen ürünün ({plan.Entity.Name}) birimiyle uyuşmuyor.";
                    plan = null;
                }
            }

            if (raw.Cells.Count == 0)
            {
                continue; // fiyatı olmayan satır: yok sayılır
            }

            foreach (var (date, priceText) in raw.Cells)
            {
                var row = new PlannedPrice { RowNumber = raw.RowNumber, Section = "History", ProductName = label.Length == 0 ? null : label, Product = plan, Date = date };
                rows.Add(row);
                if (labelError is not null)
                {
                    row.Errors.Add(labelError);
                }

                if (!ExcelSupport.TryParseAmount(priceText, out var price))
                {
                    row.Errors.Add("Birim fiyat geçersiz (yalnızca rakam ve en fazla bir ondalık ayırıcı; binlik ayırıcı kabul edilmez).");
                }
                else
                {
                    row.UnitPrice = price;
                    ValidatePrice(price, row);
                }
            }
        }

        // ---------- 3) Karşılaştırma: veritabanı ve dosya içi tekrarlar ----------
        var firstInFile = new Dictionary<(Guid, DateOnly), PlannedPrice>();
        foreach (var row in rows.Where(r => r.Errors.Count == 0))
        {
            var key = (row.Product!.Entity.Id, row.Date!.Value);
            if (!row.Product.IsNew && activePrices.TryGetValue(key, out var stored))
            {
                if (stored == row.UnitPrice)
                {
                    row.Status = PriceImportRowStatus.Unchanged; // aynı değer zaten kayıtlı
                }
                else
                {
                    row.Errors.Add($"Bu ürün için {row.Date:dd.MM.yyyy} tarihinde farklı bir fiyat kayıtlı ({stored:0.####}). Fiyat üzerine yazılmaz; yanlışsa önce Fiyatlar ekranından iptal edin.");
                }

                // Dosyadaki ilk satır bu anahtarın sahibidir (aynı değerse sonraki tekrarlar da Unchanged olur).
                firstInFile.TryAdd(key, row);
                continue;
            }

            if (firstInFile.TryGetValue(key, out var first))
            {
                if (first.UnitPrice == row.UnitPrice)
                {
                    row.Status = PriceImportRowStatus.Unchanged;
                    row.Warnings.Add($"Aynı ürün ve tarih için aynı fiyat dosyada daha önce geçti (satır {first.RowNumber}); atlanır.");
                }
                else
                {
                    row.Errors.Add($"Aynı ürün ve tarih için dosyada farklı bir fiyat daha var (satır {first.RowNumber}).");
                }

                continue;
            }

            firstInFile[key] = row;
            row.Status = PriceImportRowStatus.Create;
        }

        foreach (var row in rows.Where(r => r.Errors.Count > 0))
        {
            row.Status = PriceImportRowStatus.Error;
        }

        // Uyarılar: pasif ürüne fiyat.
        foreach (var row in rows.Where(r => r.Errors.Count == 0 && r.Product is { IsNew: false, Entity.IsActive: false }))
        {
            row.Warnings.Add("Ürün pasif; fiyat yine de eklenir.");
        }

        var used = rows.Where(r => r.Product is not null && r.Status != PriceImportRowStatus.Error).Select(r => r.Product!).Distinct().ToList();
        // Yeni firmaların yalnızca kullanılanları (hatalı dosya zaten yazılmaz; sayı önizlemede doğru görünsün).
        var usedSupplierIds = used.Select(p => p.Entity.SupplierId ?? p.SupplierToAssign).Where(id => id is not null).Select(id => id!.Value).ToHashSet();
        return new PriceImportPlan(rows, used, newSuppliers.Where(s => usedSupplierIds.Contains(s.Id)).ToList());
    }

    private ProductPlan? ResolveCurrentProduct(
        RawCurrentPriceRow raw, PlannedPrice row, List<Product> dbProducts,
        Dictionary<string, Product> existingByNameKey, Dictionary<string, Product> existingByCode,
        Dictionary<string, ProductPlan> newByNameKey, HashSet<string> usedCodes, Func<Product, bool, ProductPlan> planOf, DateTime nowUtc)
    {
        var name = row.ProductName!;
        var unit = PriceImportInference.ParseUnit(raw.Unit);
        if (unit is null)
        {
            row.Errors.Add("Ölçü birimi tanınmadı (beklenen: kg, çuval, adet, saat).");
        }

        var explicitCategory = string.IsNullOrWhiteSpace(raw.Category) ? (ProductCategory?)null : PriceImportInference.ParseCategory(raw.Category);
        if (!string.IsNullOrWhiteSpace(raw.Category) && explicitCategory is null)
        {
            row.Errors.Add("Kategori tanınmadı (beklenen: Süt, Yem, Gübre, İlaç, Su, Makine).");
        }

        var category = explicitCategory ?? PriceImportInference.InferCategory(name, unit);

        // Süt: sistemde tek ve sabit ürün; dosyadaki ad ne olursa olsun (ör. "Alınan Süt (Çiğ İnek Sütü)") ona eşlenir, yeni süt ürünü açılmaz.
        if (category == ProductCategory.Milk)
        {
            var milk = dbProducts.FirstOrDefault(p => p.Id == WellKnownProducts.MilkId);
            if (milk is null)
            {
                row.Errors.Add("Süt ürünü sistemde bulunamadı (veritabanı hazırlığı eksik).");
                return null;
            }

            if (unit is not null && unit != ProductUnit.Kg)
            {
                row.Errors.Add("Süt kg biriminde olmalı.");
                return null;
            }

            var milkPlan = planOf(milk, false);
            milkPlan.Names.Add(name);
            return milkPlan;
        }

        // Var olan ürün: önce kod (varsa), sonra ad.
        Product? existing = null;
        if (raw.Code.Trim().Length > 0)
        {
            existingByCode.TryGetValue(raw.Code.Trim(), out existing);
        }

        existing ??= existingByNameKey.GetValueOrDefault(ExcelSupport.Key(name));
        if (existing is not null)
        {
            if (unit is not null && unit != existing.Unit)
            {
                row.Errors.Add($"Dosyadaki birim, sistemdeki ürünün ({existing.Name}) birimiyle uyuşmuyor.");
                return null;
            }

            var plan = planOf(existing, false);
            plan.Names.Add(name);
            return plan;
        }

        // Yeni ürün: aynı dosyada aynı ad bir kez oluşturulur.
        if (newByNameKey.TryGetValue(ExcelSupport.Key(name), out var already))
        {
            if (unit is not null && unit != already.Entity.Unit)
            {
                row.Errors.Add("Aynı ürün dosyada farklı birimlerle geçiyor.");
                return null;
            }

            return already;
        }

        if (category is null)
        {
            row.Errors.Add("Ürünün kategorisi belirlenemedi (adında yem, gübre, ilaç, sulama, makine ya da süt geçmeli; ya da 'Kategori' sütunu ekleyin).");
            return null;
        }

        if (unit is not null && unit != ProductRules.UnitOf(category.Value))
        {
            row.Errors.Add("Ölçü birimi kategoriye uymuyor (süt kg, yem/gübre çuval, ilaç adet, su/makine saat).");
            return null;
        }

        if (unit is null)
        {
            return null; // birim hatası zaten eklendi
        }

        string code;
        if (raw.Code.Trim().Length > 0)
        {
            code = raw.Code.Trim().ToUpperInvariant();
            if (!CodePattern().IsMatch(code))
            {
                row.Errors.Add("Ürün kodu 2-32 karakter olmalı; harf, rakam ve tire içerebilir.");
                return null;
            }

            if (!usedCodes.Add(code))
            {
                row.Errors.Add("Bu ürün kodu başka bir üründe kullanılıyor.");
                return null;
            }
        }
        else
        {
            code = NextCode(category.Value, usedCodes);
        }

        var product = new Product { Code = code, Name = name, Category = category.Value, Unit = unit.Value, CreatedAtUtc = nowUtc };
        var created = planOf(product, true);
        newByNameKey[ExcelSupport.Key(name)] = created;
        return created;
    }

    private static string NextCode(ProductCategory category, HashSet<string> usedCodes)
    {
        var prefix = PriceImportInference.CodePrefix(category);
        var pattern = new Regex($"^{prefix}-(\\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var max = usedCodes.Select(c => pattern.Match(c)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, global::System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        var code = $"{prefix}-{max + 1:000}";
        usedCodes.Add(code);
        return code;
    }

    private static void ApplySupplier(
        string firmName, PlannedPrice row, ProductPlan plan, Dictionary<string, Supplier> byName,
        Dictionary<Guid, string> nameById, List<Supplier> newSuppliers, DateTime nowUtc)
    {
        if (firmName.Length > 200)
        {
            row.Errors.Add("Firma adı en fazla 200 karakter olabilir.");
            return;
        }

        var lower = firmName.ToLowerInvariant();
        if (!byName.TryGetValue(lower, out var supplier))
        {
            supplier = new Supplier { Name = firmName, CreatedAtUtc = nowUtc };
            byName[lower] = supplier;
            newSuppliers.Add(supplier);
        }

        var isNewSupplier = newSuppliers.Contains(supplier);
        if (plan.IsNew)
        {
            plan.Entity.SupplierId ??= supplier.Id;
            plan.SupplierIsNew = isNewSupplier && plan.Entity.SupplierId == supplier.Id;
        }
        else if (plan.Entity.SupplierId is null)
        {
            plan.SupplierToAssign ??= supplier.Id;
            plan.SupplierIsNew = isNewSupplier && plan.SupplierToAssign == supplier.Id;
        }
        else if (plan.Entity.SupplierId != supplier.Id)
        {
            var current = nameById.TryGetValue(plan.Entity.SupplierId.Value, out var n) ? n : "kayıtlı firma";
            row.Warnings.Add($"Ürünün kayıtlı firması ({current}) dosyadakinden farklı; firma değiştirilmedi.");
        }
    }

    private static void ValidatePrice(decimal price, PlannedPrice row)
    {
        if (price <= 0)
        {
            row.Errors.Add("Birim fiyat 0'dan büyük olmalı.");
        }
        else if (price > ProductRules.MaxUnitPrice)
        {
            row.Errors.Add($"Birim fiyat en fazla {ProductRules.MaxUnitPrice:N0} olabilir.");
        }
        else if (decimal.Round(price, ProductRules.MaxUnitPriceDecimals) != price)
        {
            row.Errors.Add($"Birim fiyat en fazla {ProductRules.MaxUnitPriceDecimals} ondalık basamaklı olabilir.");
        }
    }
}
