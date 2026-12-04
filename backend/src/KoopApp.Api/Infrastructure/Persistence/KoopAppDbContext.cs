using KoopApp.Api.Features.Auth;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Features.Users;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Infrastructure.Persistence;

public class KoopAppDbContext(DbContextOptions<KoopAppDbContext> options)
    : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<MemberOpeningBalance> MemberOpeningBalances => Set<MemberOpeningBalance>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Price> Prices => Set<Price>();
    public DbSet<MilkRecord> MilkRecords => Set<MilkRecord>();
    public DbSet<RoleAssignmentProposal> RoleAssignmentProposals => Set<RoleAssignmentProposal>();
    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<LoginThrottle> LoginThrottles => Set<LoginThrottle>();
    public DbSet<LoginNationalIdThrottle> LoginNationalIdThrottles => Set<LoginNationalIdThrottle>();

    /// <summary>Data Protection anahtar halkası. DİKKAT: bu tablo kaybolursa şifreli TC'ler çözülemez (bkz. backend/README.md).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Para alanları için varsayılan: numeric(18,2). Kural: para her zaman decimal (CLAUDE.md "Temel Teknik Kurallar").
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Identity tablolarından "AspNet" öneki kaldırılır; şema okunaklı olsun.
        modelBuilder.Entity<ApplicationUser>().ToTable("Users");
        modelBuilder.Entity<ApplicationRole>().ToTable("Roles");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>>().ToTable("UserRoles");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserClaim<Guid>>().ToTable("UserClaims");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().ToTable("UserLogins");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>>().ToTable("UserTokens");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityRoleClaim<Guid>>().ToTable("RoleClaims");

        modelBuilder.Entity<ApplicationRole>().Property(r => r.DisplayName).HasMaxLength(100);
        modelBuilder.Entity<ApplicationUser>().Property(u => u.FullName).HasMaxLength(200);
        // Metin olarak saklanır (okunaklı); enum sırası değişse de veri bozulmaz.
        modelBuilder.Entity<ApplicationUser>().Property(u => u.NationalIdEncrypted).HasMaxLength(512);
        modelBuilder.Entity<ApplicationUser>().Property(u => u.NationalIdHash).HasMaxLength(64);
        // Aynı TC iki hesapta olamaz. PostgreSQL benzersiz indeksi birden çok NULL'a izin verir (TC'siz teknik hesaplar çakışmaz).
        modelBuilder.Entity<ApplicationUser>().HasIndex(u => u.NationalIdHash).IsUnique();
        // Bir telefon tek hesaba aittir (belge, ilke 10; OTP o telefona gider). Üye telefonu ayrıca Members'ta benzersizdir;
        // burası üye olmayan personeli de kapsar. Telefonsuz (NULL) teknik hesaplar çakışmaz.
        modelBuilder.Entity<ApplicationUser>().HasIndex(u => u.PhoneNumber).IsUnique().HasFilter("\"PhoneNumber\" IS NOT NULL").HasDatabaseName("IX_Users_PhoneNumber");
        modelBuilder.Entity<ApplicationUser>().Property(u => u.AccountStatus).HasConversion<string>().HasMaxLength(32);

        // Varlık yapılandırmaları ayrı IEntityTypeConfiguration sınıflarında tutulup buradan toplu uygulanır.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KoopAppDbContext).Assembly);
    }
}
