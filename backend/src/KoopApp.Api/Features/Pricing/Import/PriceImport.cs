using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Imports;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Pricing.Import;

public sealed record PreviewPriceImportQuery(Stream Content, string FileName, long Length) : IXlsxUpload;

public sealed class PreviewPriceImportValidator : XlsxUploadValidator<PreviewPriceImportQuery>;

/// <summary>Dosyayı değerlendirir, veritabanına HİÇBİR ŞEY yazmaz.</summary>
internal sealed class PreviewPriceImportHandler(PriceImportAnalyzer analyzer, ImportGate gate)
    : IQueryHandler<PreviewPriceImportQuery, PriceImportReport>
{
    public async Task<PriceImportReport> HandleAsync(PreviewPriceImportQuery query, CancellationToken cancellationToken)
    {
        using var lease = gate.Enter(); // doluysa 429 + import_busy
        var plan = await analyzer.AnalyzeAsync(query.Content, cancellationToken);
        return plan.ToReport(applied: false);
    }
}

public sealed record ImportPricesCommand(Stream Content, string FileName, long Length) : IXlsxUpload;

public sealed class ImportPricesValidator : XlsxUploadValidator<ImportPricesCommand>;

/// <summary>
/// Önizlemeyle aynı analizi yapar; HATA YOKSA hepsini tek SaveChanges (= tek transaction) ile yazar: hepsi ya da hiçbiri.
/// Fiyatlar yeni satır olarak eklenir, hiçbir mevcut fiyat değiştirilmez.
/// </summary>
internal sealed class ImportPricesHandler(
    PriceImportAnalyzer analyzer, KoopAppDbContext db, ICurrentUser user, TimeProvider time, IAuditEvents audit, ImportGate gate)
    : ICommandHandler<ImportPricesCommand, PriceImportReport>
{
    public async Task<PriceImportReport> HandleAsync(ImportPricesCommand command, CancellationToken cancellationToken)
    {
        using var lease = gate.Enter();
        var plan = await analyzer.AnalyzeAsync(command.Content, cancellationToken);
        if (plan.HasErrors)
        {
            return plan.ToReport(applied: false);
        }

        var nowUtc = time.GetUtcNow().UtcDateTime;

        db.Suppliers.AddRange(plan.NewSuppliers);
        db.Products.AddRange(plan.UsedProducts.Where(p => p.IsNew).Select(p => p.Entity));

        // Var olan ürünün boş firması doldurulur (dolu firma değişmez).
        var toAssign = plan.UsedProducts.Where(p => !p.IsNew && p.SupplierToAssign is not null).ToList();
        if (toAssign.Count > 0)
        {
            var ids = toAssign.Select(p => p.Entity.Id).ToList();
            var tracked = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
            foreach (var p in toAssign)
            {
                tracked[p.Entity.Id].SupplierId ??= p.SupplierToAssign;
            }
        }

        foreach (var row in plan.Rows.Where(r => r.Status == PriceImportRowStatus.Create))
        {
            db.Prices.Add(new Price
            {
                ProductId = row.Product!.Entity.Id,
                EffectiveFrom = row.Date!.Value,
                UnitPrice = row.UnitPrice!.Value,
                Source = "Excel",
                CreatedByUserId = user.UserId,
                CreatedAtUtc = nowUtc,
            });
        }

        var summary = plan.Summary();
        audit.Record(db, AuditActions.PricesImported, "PriceImport", Guid.CreateVersion7().ToString(), AuditCategory.Financial,
            new { summary.TotalRows, summary.Create, summary.Unchanged, summary.NewProducts, summary.NewSuppliers, summary.WarningCount });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Analizle yazma arasında başka bir işlem aynı fiyatı/ürün kodunu yazdı (yarış): 500 yerine anlaşılır 409.
            throw new ImportConflictException();
        }

        return plan.ToReport(applied: true);
    }
}
