using KoopApp.Api.Common.Cqrs;

namespace KoopApp.Api.Features.Members.Import;

public sealed record PreviewMemberImportQuery(Stream Content, string FileName, long Length, string OpeningBalancePeriod)
    : IMemberImportRequest;

public sealed class PreviewMemberImportValidator : MemberImportRequestValidator<PreviewMemberImportQuery>;

/// <summary>Dosyayı değerlendirir, veritabanına HİÇBİR ŞEY yazmaz.</summary>
internal sealed class PreviewMemberImportHandler(MemberImportAnalyzer analyzer, ImportGate gate)
    : IQueryHandler<PreviewMemberImportQuery, MemberImportReport>
{
    public async Task<MemberImportReport> HandleAsync(PreviewMemberImportQuery query, CancellationToken cancellationToken)
    {
        using var lease = gate.Enter(); // doluysa 429 + import_busy
        var plan = await analyzer.AnalyzeAsync(query.Content, query.OpeningBalancePeriod.Trim(), cancellationToken);
        return plan.ToReport(applied: false);
    }
}
