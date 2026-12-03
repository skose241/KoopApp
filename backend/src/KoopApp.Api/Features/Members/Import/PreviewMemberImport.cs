using KoopApp.Api.Common.Cqrs;

namespace KoopApp.Api.Features.Members.Import;

public sealed record PreviewMemberImportQuery(Stream Content, string FileName, long Length, string OpeningBalancePeriod)
    : IMemberImportRequest;

public sealed class PreviewMemberImportValidator : MemberImportRequestValidator<PreviewMemberImportQuery>;

/// <summary>Dosyayı değerlendirir, veritabanına HİÇBİR ŞEY yazmaz.</summary>
internal sealed class PreviewMemberImportHandler(MemberImportAnalyzer analyzer)
    : IQueryHandler<PreviewMemberImportQuery, MemberImportReport>
{
    public async Task<MemberImportReport> HandleAsync(PreviewMemberImportQuery query, CancellationToken cancellationToken)
    {
        var plan = await analyzer.AnalyzeAsync(query.Content, query.OpeningBalancePeriod.Trim(), cancellationToken);
        return plan.ToReport(applied: false);
    }
}
