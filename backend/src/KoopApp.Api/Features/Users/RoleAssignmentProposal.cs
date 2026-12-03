using System.Text.Json.Serialization;
using KoopApp.Api.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KoopApp.Api.Features.Users;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProposalStatus
{
    /// <summary>Admin önerdi, Yönetim Kurulu kararını bekliyor.</summary>
    Pending = 0,

    /// <summary>Kurul onayladı; rol kişiye atandı.</summary>
    Approved = 1,

    /// <summary>Kurul reddetti; rol atanmadı.</summary>
    Rejected = 2,

    /// <summary>Admin, karar verilmeden önce geri çekti.</summary>
    Withdrawn = 3,
}

/// <summary>
/// Mali rol atama önerisi (belge, ilke 9): Admin önerir, Yönetim Kurulu üyesi onaylayınca rol atanır.
/// Kayıt kalıcıdır ve karar verildikten sonra da durur: kim önerdi, kim karar verdi, ne zaman, sonuç.
/// </summary>
// Kişisel veri YOKTUR (yalnızca Guid kimlikler); bu yüzden audit'te maskeleme gerekmez. Audit olayları ayrıca özel eylemlerle yazılır
// (AuditActions.RoleProposed vb.); varlığın kendisi IAuditable DEĞİL: aynı bilgi iki kez (genel Created/Updated + özel eylem) yazılmasın.
public class RoleAssignmentProposal
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>Rolün verileceği kişi (ApplicationUser).</summary>
    public Guid TargetUserId { get; init; }

    public Guid RoleId { get; init; }

    public Guid ProposedByUserId { get; init; }

    public DateTime ProposedAtUtc { get; init; }

    public ProposalStatus Status { get; set; } = ProposalStatus.Pending;

    /// <summary>Onaylayan, reddeden ya da geri çeken kişi.</summary>
    public Guid? DecidedByUserId { get; set; }

    public DateTime? DecidedAtUtc { get; set; }
}

public sealed class RoleAssignmentProposalConfiguration : IEntityTypeConfiguration<RoleAssignmentProposal>
{
    public void Configure(EntityTypeBuilder<RoleAssignmentProposal> builder)
    {
        builder.ToTable("RoleAssignmentProposals");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);

        // Aynı kişi + rol için aynı anda tek bekleyen öneri olabilir.
        builder.HasIndex(p => new { p.TargetUserId, p.RoleId }).IsUnique().HasFilter("\"Status\" = 'Pending'");
        builder.HasIndex(p => new { p.Status, p.ProposedAtUtc });

        // Kayıtlar kalıcı tarihçedir: kullanıcı/rol silinmeye çalışılırsa engellenir (Restrict), sessizce kaybolmaz.
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationRole>().WithMany().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.ProposedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
