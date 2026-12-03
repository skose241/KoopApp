using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KoopApp.Api.Features.Auth;

public sealed class OtpChallengeConfiguration : IEntityTypeConfiguration<OtpChallenge>
{
    public void Configure(EntityTypeBuilder<OtpChallenge> builder)
    {
        builder.ToTable("OtpChallenges");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Purpose).HasConversion<string>().HasMaxLength(32);
        builder.Property(c => c.NationalIdHash).HasMaxLength(64).IsRequired();
        builder.Property(c => c.PhoneHash).HasMaxLength(64).IsRequired();
        builder.Property(c => c.CodeHash).HasMaxLength(64).IsRequired();
        builder.Property(c => c.SetupTokenHash).HasMaxLength(64);

        // PostgreSQL xmin: satır her güncellendiğinde değişir; iki istek aynı OTP'yi aynı anda doğrularsa yalnızca biri yazabilir.
        builder.Property(c => c.Version).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

        // Hız sınırı sorguları: "bu TC/telefon için son 1 saatteki istekler".
        builder.HasIndex(c => new { c.NationalIdHash, c.CreatedAtUtc });
        builder.HasIndex(c => new { c.PhoneHash, c.CreatedAtUtc });
        builder.HasIndex(c => c.SetupTokenHash).IsUnique().HasFilter("\"SetupTokenHash\" IS NOT NULL");
        // UserId'ye yabancı anahtar YOK: eşleşmeyen istekler null taşır, kullanıcı silinse bile kayıt zararsızdır.
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => t.FamilyId);
        builder.HasIndex(t => t.UserId);
        builder.HasOne<KoopApp.Api.Identity.ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
