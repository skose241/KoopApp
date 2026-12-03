using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Domain.Members;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Infrastructure.Persistence;

public sealed class BootstrapAdminOptions
{
    public const string SectionName = "Bootstrap:Admin";

    public string NationalId { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
}

/// <summary>
/// Web'e ilk girişi yapacak admin yoksa bir tane oluşturur. İdempotenttir.
/// </summary>
// KARAR: Admin ŞİFRESİZ ve PendingActivation oluşturulur; şifresini normal aktivasyon akışıyla (TC + telefon + SMS kodu) kendisi
// belirler. Neden: yapılandırmaya/ortam değişkenine şifre yazmak (ve sızdırmak) riskini hiç doğurmaz; ayrı bir "ilk şifre" yolu da gerekmez.
// Yapılandırma boşsa hiçbir şey yapılmaz (production'da değerler ortam değişkeniyle verilir, ilk kurulumdan sonra kaldırılabilir).
public sealed class BootstrapAdminSeeder(
    KoopAppDbContext db,
    IOptions<BootstrapAdminOptions> options,
    INationalIdProtector protector,
    ILookupNormalizer normalizer,
    ILogger<BootstrapAdminSeeder> logger)
{
    public const string AdminUserName = "admin";

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var config = options.Value;
        if (string.IsNullOrWhiteSpace(config.NationalId) && string.IsNullOrWhiteSpace(config.PhoneNumber))
        {
            return;
        }

        if (!NationalIdValidator.IsValid(config.NationalId) || !TurkishMobileNumber.TryNormalize(config.PhoneNumber, out var phone) || string.IsNullOrWhiteSpace(config.FullName))
        {
            // Değerler loga yazılmaz. Yanlış yapılandırma sessizce geçilmez: admin'siz kalmak daha kötüdür.
            throw new InvalidOperationException(
                "'Bootstrap:Admin' yapılandırması geçersiz: geçerli TC (kontrol haneli), cep telefonu ve ad soyad gerekli.");
        }

        var adminRole = await db.Roles.SingleOrDefaultAsync(r => r.NormalizedName == normalizer.NormalizeName(Roles.Admin), cancellationToken)
                        ?? throw new InvalidOperationException("Admin rolü bulunamadı; rol seed'i çalışmamış.");

        if (await db.UserRoles.AnyAsync(ur => ur.RoleId == adminRole.Id, cancellationToken))
        {
            return; // zaten bir admin var
        }

        var hash = protector.ComputeLookupHash(config.NationalId);
        if (await db.Users.AnyAsync(u => u.NationalIdHash == hash || u.NormalizedUserName == normalizer.NormalizeName(AdminUserName), cancellationToken))
        {
            // Bu TC başka bir hesaba ait (ör. üye): onu sessizce admin yapmak güvenlik kararıdır, otomatik verilmez.
            logger.LogWarning("Bootstrap admin oluşturulmadı: yapılandırılan TC ya da '{UserName}' kullanıcı adı başka bir hesapta zaten var.", AdminUserName);
            return;
        }

        var user = new ApplicationUser
        {
            UserName = AdminUserName,
            NormalizedUserName = normalizer.NormalizeName(AdminUserName),
            FullName = config.FullName.Trim(),
            PhoneNumber = phone,
            NationalIdEncrypted = protector.Encrypt(config.NationalId),
            NationalIdHash = hash,
            IsActive = true,
            AccountStatus = AccountStatus.PendingActivation,
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };
        db.Users.Add(user);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = adminRole.Id });
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Bootstrap admin oluşturuldu (aktivasyon bekliyor).");
    }
}
