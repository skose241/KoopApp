using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KoopApp.Api.Features.Pricing;

public sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("Suppliers", t => t.HasCheckConstraint("CK_Suppliers_Contract_Order", "\"ContractEnd\" IS NULL OR \"ContractStart\" IS NULL OR \"ContractEnd\" >= \"ContractStart\""));
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(200).IsRequired();
        builder.Property(s => s.Note).HasMaxLength(1000);
    }
}

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Code).HasMaxLength(32).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(200).IsRequired();
        // Metin olarak saklanır (okunaklı); enum sırası değişse de veri bozulmaz.
        builder.Property(p => p.Category).HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.Unit).HasConversion<string>().HasMaxLength(16);

        builder.HasIndex(p => p.Code).IsUnique();
        // Süt tek ve sabit üründür: veritabanı da ikinci bir süt ürününe izin vermez (kod hatası olsa bile).
        builder.HasIndex(p => p.Category).IsUnique().HasFilter("\"Category\" = 'Milk'").HasDatabaseName("IX_Products_SingleMilk");

        builder.HasOne<Supplier>().WithMany().HasForeignKey(p => p.SupplierId).OnDelete(DeleteBehavior.Restrict);

        // Süt ürünü seed: migration'a yazılır; kimliği sabittir (WellKnownProducts).
        builder.HasData(new
        {
            Id = WellKnownProducts.MilkId,
            Code = WellKnownProducts.MilkCode,
            Name = WellKnownProducts.MilkName,
            Category = ProductCategory.Milk,
            Unit = ProductUnit.Kg,
            IsActive = true,
            CreatedAtUtc = new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc),
        });
    }
}

public sealed class PriceConfiguration : IEntityTypeConfiguration<Price>
{
    public void Configure(EntityTypeBuilder<Price> builder)
    {
        builder.ToTable("Prices", t =>
        {
            t.HasCheckConstraint("CK_Prices_UnitPrice_Positive", "\"UnitPrice\" > 0");
            // İptal bilgisi ya hep dolu ya hep boş: yarım iptal kaydı olmasın.
            t.HasCheckConstraint("CK_Prices_Cancel_AllOrNone",
                "(\"CancelledAtUtc\" IS NULL AND \"CancelledByUserId\" IS NULL AND \"CancelReason\" IS NULL) OR (\"CancelledAtUtc\" IS NOT NULL AND \"CancelledByUserId\" IS NOT NULL AND \"CancelReason\" IS NOT NULL)");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.UnitPrice).HasPrecision(18, 4);
        builder.Property(p => p.Source).HasMaxLength(16).IsRequired();
        builder.Property(p => p.CancelReason).HasMaxLength(500);
        builder.Ignore(p => p.IsCancelled);

        // Aynı ürün + başlangıç tarihi için TEK iptal edilmemiş fiyat (iptal edilenler istenildiği kadar olabilir).
        builder.HasIndex(p => new { p.ProductId, p.EffectiveFrom }).IsUnique().HasFilter("\"CancelledAtUtc\" IS NULL").HasDatabaseName("IX_Prices_Product_EffectiveFrom_Active");

        builder.HasOne<Product>().WithMany().HasForeignKey(p => p.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
