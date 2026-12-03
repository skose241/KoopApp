using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KoopApp.Api.Features.Members;

public sealed class MemberConfiguration : IEntityTypeConfiguration<Member>
{
    public void Configure(EntityTypeBuilder<Member> builder)
    {
        builder.ToTable("Members");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever(); // anahtar istemcide üretilir (audit gereği)

        builder.Property(m => m.MemberCode).HasMaxLength(32).IsRequired();
        builder.Property(m => m.NationalIdEncrypted).HasMaxLength(512).IsRequired();
        builder.Property(m => m.NationalIdHash).HasMaxLength(64).IsRequired();
        builder.Property(m => m.FullName).HasMaxLength(200).IsRequired();
        builder.Property(m => m.PhoneNumber).HasMaxLength(16).IsRequired();
        builder.Property(m => m.Neighborhood).HasMaxLength(200).IsRequired();

        builder.HasIndex(m => m.MemberCode).IsUnique();
        // Aynı TC iki üyede olamaz: arama hash'i üzerinden benzersizlik (şifreli metin her seferinde farklı olduğundan onda yapılamaz).
        builder.HasIndex(m => m.NationalIdHash).IsUnique();
        // Giriş TC + telefon eşleşmesiyle ve OTP telefona gittiği için bir numara tek üyeye ait olmalı.
        builder.HasIndex(m => m.PhoneNumber).IsUnique();
        builder.HasIndex(m => m.UserId).IsUnique(); // 1:1

        builder.HasOne(m => m.User).WithOne().HasForeignKey<Member>(m => m.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class MemberOpeningBalanceConfiguration : IEntityTypeConfiguration<MemberOpeningBalance>
{
    public void Configure(EntityTypeBuilder<MemberOpeningBalance> builder)
    {
        builder.ToTable("MemberOpeningBalances", t => t.HasCheckConstraint("CK_MemberOpeningBalances_Period_FirstDay", "date_part('day', \"AsOfPeriod\") = 1"));
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.Property(b => b.Amount).HasPrecision(18, 2);
        builder.Property(b => b.Source).HasMaxLength(50).IsRequired();

        // Üye başına tek açılış bakiyesi.
        builder.HasIndex(b => b.MemberId).IsUnique();
        builder.HasOne<Member>().WithOne().HasForeignKey<MemberOpeningBalance>(b => b.MemberId).OnDelete(DeleteBehavior.Restrict);
    }
}
