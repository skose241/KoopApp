using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Persistence;
using KoopApp.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Features.Members.Import;

public sealed record ImportMembersCommand(Stream Content, string FileName, long Length, string OpeningBalancePeriod)
    : IMemberImportRequest;

public sealed class ImportMembersValidator : MemberImportRequestValidator<ImportMembersCommand>;

/// <summary>
/// Önizlemeyle aynı analizi yapar; HATA YOKSA hepsini tek SaveChanges (= tek transaction) ile yazar.
/// </summary>
// Neden hepsi ya da hiçbiri: yarım yüklenmiş üye listesi, hangi satırların girdiğini bilmeden tekrar yüklemeyi riskli kılar.
// Tek SaveChanges: üyeler, kullanıcılar, roller, açılış bakiyeleri ve audit kayıtları birlikte yazılır ya da birlikte geri alınır.
internal sealed class ImportMembersHandler(
    MemberImportAnalyzer analyzer,
    KoopAppDbContext db,
    INationalIdProtector protector,
    ILookupNormalizer normalizer,
    IAuditEvents auditEvents,
    ImportGate gate)
    : ICommandHandler<ImportMembersCommand, MemberImportReport>
{
    private const string Source = "ExcelImport";

    public async Task<MemberImportReport> HandleAsync(ImportMembersCommand command, CancellationToken cancellationToken)
    {
        using var lease = gate.Enter(); // doluysa 429 + import_busy
        var periodText = command.OpeningBalancePeriod.Trim();
        var plan = await analyzer.AnalyzeAsync(command.Content, periodText, cancellationToken);
        if (plan.HasErrors)
        {
            return plan.ToReport(applied: false);
        }

        MemberImportPeriod.TryParse(periodText, out var period); // doğrulayıcı geçerliliğini zaten denetledi

        var farmerRole = await db.Roles.SingleOrDefaultAsync(r => r.NormalizedName == normalizer.NormalizeName(Roles.Farmer), cancellationToken)
                         ?? throw new InvalidOperationException($"'{Roles.Farmer}' rolü bulunamadı; rol seed'i çalışmamış.");

        var updates = plan.Rows.Where(r => r.Status == MemberImportRowStatus.Update).ToList();
        var userIds = updates.Select(r => r.Existing!.UserId).ToList();
        var usersToUpdate = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, cancellationToken);

        foreach (var row in plan.Rows)
        {
            var p = row.Parsed!;
            switch (row.Status)
            {
                case MemberImportRowStatus.Create:
                    var user = new ApplicationUser
                    {
                        UserName = p.Code,
                        NormalizedUserName = normalizer.NormalizeName(p.Code),
                        FullName = p.FullName,
                        PhoneNumber = p.PhoneE164,
                        NationalIdEncrypted = protector.Encrypt(p.NationalId),
                        NationalIdHash = row.NationalIdHash!,
                        IsActive = true,
                        // Şifresiz hesap: kullanıcı TC + telefon + OTP ile gelip kendi şifresini belirleyene kadar bekler.
                        AccountStatus = AccountStatus.PendingActivation,
                        SecurityStamp = Guid.NewGuid().ToString("N"),
                    };
                    var member = new Member
                    {
                        MemberCode = p.Code,
                        FullName = p.FullName,
                        PhoneNumber = p.PhoneE164,
                        Neighborhood = p.Neighborhood,
                        UserId = user.Id,
                    };
                    db.Users.Add(user);
                    db.Members.Add(member);
                    db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = farmerRole.Id });
                    // Açılış bakiyesi YALNIZCA oluşturma anında yazılır (Update/Unchanged satırlarda hiç dokunulmaz).
                    db.MemberOpeningBalances.Add(new MemberOpeningBalance
                    {
                        MemberId = member.Id,
                        Amount = p.Balance,
                        AsOfPeriod = period,
                        Source = Source,
                    });
                    break;

                case MemberImportRowStatus.Update:
                    var existing = row.Existing!;
                    existing.FullName = p.FullName;
                    existing.PhoneNumber = p.PhoneE164;
                    existing.Neighborhood = p.Neighborhood;
                    // Hesap bilgisi üyeyle tutarlı kalsın (OTP bu telefona gidecek).
                    if (usersToUpdate.TryGetValue(existing.UserId, out var linkedUser))
                    {
                        linkedUser.FullName = p.FullName;
                        linkedUser.PhoneNumber = p.PhoneE164;
                    }

                    break;
            }
        }

        var summary = plan.Summary();
        // Özet olayı (kim, ne zaman: interceptor'ın aynı mantığıyla). Yalnızca sayılar; kişisel veri yok.
        auditEvents.Record(db, AuditActions.MembersImported, "MemberImport", Guid.CreateVersion7().ToString(), AuditCategory.Technical,
            new
            {
                OpeningBalancePeriod = periodText,
                summary.TotalRows,
                summary.Create,
                summary.Update,
                summary.Unchanged,
                summary.WarningCount,
            });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Analizle yazma arasında başka bir içe aktarma aynı üye kodu/TC/telefonu yazdı (yarış): 500 yerine anlaşılır 409.
            throw new ImportConflictException();
        }

        return plan.ToReport(applied: true);
    }
}
