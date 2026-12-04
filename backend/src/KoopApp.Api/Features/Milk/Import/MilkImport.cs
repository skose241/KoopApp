using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Imports;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Milk.Import;

public sealed record PreviewMilkImportQuery(Stream Content, string FileName, long Length) : IXlsxUpload;

public sealed class PreviewMilkImportValidator : XlsxUploadValidator<PreviewMilkImportQuery>;

/// <summary>Dosyayı değerlendirir, veritabanına HİÇBİR ŞEY yazmaz.</summary>
internal sealed class PreviewMilkImportHandler(MilkImportAnalyzer analyzer, ImportGate gate)
    : IQueryHandler<PreviewMilkImportQuery, MilkImportReport>
{
    public async Task<MilkImportReport> HandleAsync(PreviewMilkImportQuery query, CancellationToken cancellationToken)
    {
        using var lease = gate.Enter(); // doluysa 429 + import_busy
        return (await analyzer.AnalyzeAsync(query.Content, cancellationToken)).ToReport(applied: false);
    }
}

public sealed record ImportMilkCommand(Stream Content, string FileName, long Length) : IXlsxUpload;

public sealed class ImportMilkValidator : XlsxUploadValidator<ImportMilkCommand>;

/// <summary>
/// Önizlemeyle aynı analizi yapar; HATA YOKSA hepsini tek SaveChanges (= tek transaction) ile yazar: hepsi ya da hiçbiri.
/// (Vardiya tablosundaki satır bazlı kayıt buradan farklıdır: orada anlık giriş vardır; burada toplu geçmiş veri ve yarım yükleme riskli.)
/// </summary>
internal sealed class ImportMilkHandler(
    MilkImportAnalyzer analyzer, KoopAppDbContext db, ICurrentUser user, TimeProvider time, IAuditEvents audit, ImportGate gate)
    : ICommandHandler<ImportMilkCommand, MilkImportReport>
{
    public async Task<MilkImportReport> HandleAsync(ImportMilkCommand command, CancellationToken cancellationToken)
    {
        using var lease = gate.Enter();
        var plan = await analyzer.AnalyzeAsync(command.Content, cancellationToken);
        if (plan.HasErrors)
        {
            return plan.ToReport(applied: false);
        }

        var now = time.GetUtcNow().UtcDateTime;
        foreach (var row in plan.Rows.Where(r => r.Status == MilkImportRowStatus.Create))
        {
            db.MilkRecords.Add(new MilkRecord
            {
                ClientRecordId = Guid.CreateVersion7(), // Excel satırının istemci kimliği yok; her satıra yeni kimlik (tekrar yüklemeyi üye+tarih+vardiya anahtarı önler)
                MemberId = row.MemberId!.Value,
                Date = row.Date!.Value,
                Shift = row.Shift!.Value,
                QuantityKg = row.QuantityKg!.Value,
                Source = MilkSource.Excel,
                EnteredByUserId = user.UserId,
                Note = row.Note,
                CreatedAtUtc = now,
            });
        }

        var summary = plan.Summary();
        audit.Record(db, AuditActions.MilkImported, "MilkImport", Guid.CreateVersion7().ToString(), AuditCategory.Financial,
            new { summary.TotalRows, summary.Create, summary.Unchanged, summary.WarningCount, summary.CreateKg });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Analizle yazma arasında başka bir işlem aynı üye/tarih/vardiyayı yazdı (yarış): 500 yerine anlaşılır 409.
            throw new ImportConflictException();
        }

        return plan.ToReport(applied: true);
    }
}
