using System.Text.Json.Serialization;
using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KoopApp.Api.Features.Milk;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MilkShift
{
    Morning,
    Evening,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MilkSource
{
    /// <summary>Çalışanın (ya da Muhasebe'nin) elle girişi.</summary>
    Employee,

    /// <summary>Ölçüm cihazından doğrudan yükleme (ileride; veri modelinde şimdiden yer var).</summary>
    Device,

    Excel,
}

/// <summary>
/// Bir üyenin bir gün/vardiyadaki süt miktarı. Silme "yumuşak"tır (DeletedAtUtc): kayıt satırı kalır, böylece tarihçe ve
/// istemci kayıt kimliği (idempotentlik) bozulmaz; listelerde ve hesaplarda silinmişler görünmez.
/// </summary>
public class MilkRecord : IAuditable
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>İstemcide (mobil/web) üretilen benzersiz kimlik: aynı kayıt iki kez gönderilirse ikinci kez yazılmaz.</summary>
    public Guid ClientRecordId { get; init; }

    public Guid MemberId { get; init; }

    /// <summary>Türkiye takvim günü.</summary>
    public DateOnly Date { get; init; }

    public MilkShift Shift { get; init; }

    /// <summary>kg, numeric(10,2).</summary>
    public decimal QuantityKg { get; set; }

    public MilkSource Source { get; init; }

    /// <summary>Giren kullanıcı; cihaz girişinde null olabilir.</summary>
    public Guid? EnteredByUserId { get; init; }

    // Serbest metin (Excel'den gelen "giren çalışan" adı da buraya düşer) kişisel veri içerebilir: audit'e yalnızca "değişti" yazılır.
    [AuditMasked]
    public string? Note { get; set; }

    public DateTime CreatedAtUtc { get; init; }
    public DateTime? UpdatedAtUtc { get; set; }

    public DateTime? DeletedAtUtc { get; set; }
    public Guid? DeletedByUserId { get; set; }
    public string? DeleteReason { get; set; }

    public bool IsDeleted => DeletedAtUtc is not null;

    public AuditCategory AuditCategory => AuditCategory.Financial;
}

public sealed class MilkRecordConfiguration : IEntityTypeConfiguration<MilkRecord>
{
    public void Configure(EntityTypeBuilder<MilkRecord> builder)
    {
        builder.ToTable("MilkRecords", t =>
        {
            // Üst sınır (2000 kg) iş kuralıdır ve kodda durur (MilkRules); veritabanı yalnızca "pozitif" şartını bekler.
            t.HasCheckConstraint("CK_MilkRecords_Quantity_Positive", "\"QuantityKg\" > 0");
            t.HasCheckConstraint("CK_MilkRecords_Delete_AllOrNone",
                "(\"DeletedAtUtc\" IS NULL AND \"DeletedByUserId\" IS NULL AND \"DeleteReason\" IS NULL) OR (\"DeletedAtUtc\" IS NOT NULL AND \"DeleteReason\" IS NOT NULL)");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.QuantityKg).HasPrecision(10, 2);
        builder.Property(r => r.Shift).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.Source).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.Note).HasMaxLength(500);
        builder.Property(r => r.DeleteReason).HasMaxLength(500);
        builder.Ignore(r => r.IsDeleted);

        // Çift kayıt önleme (istemci kimliği): silinmiş kayıtlar dahil tekil — eski bir isteğin yeniden gönderilmesi kaydı diriltmesin.
        builder.HasIndex(r => r.ClientRecordId).IsUnique();

        // Bir üye için aynı gün + vardiyada TEK (silinmemiş) kayıt. Silinen kaydın yerine yenisi girilebilir.
        builder.HasIndex(r => new { r.MemberId, r.Date, r.Shift }).IsUnique().HasFilter("\"DeletedAtUtc\" IS NULL")
            .HasDatabaseName("IX_MilkRecords_Member_Date_Shift_Active");
        builder.HasIndex(r => r.Date);

        builder.HasOne<Members.Member>().WithMany().HasForeignKey(r => r.MemberId).OnDelete(DeleteBehavior.Restrict);
    }
}
