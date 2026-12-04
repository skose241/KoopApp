using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;
using KoopApp.Api.Infrastructure.Security;
using KoopApp.Domain.Members;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KoopApp.Api.Infrastructure.Persistence;

/// <summary>Açılışta düzeltilmesi gereken yapılandırma hatası. Geliştirmede bile yutulmaz: uygulama açılmaz.</summary>
public sealed class StartupConfigurationException(string message) : InvalidOperationException(message);

public sealed class BootstrapBoardOptions
{
    public const string SectionName = "Bootstrap:Board";

    public string NationalId { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
}

/// <summary>
/// Sistemde aktif Yönetim Kurulu üyesi yokken, yapılandırmadaki kişiyi Kurul rolüyle oluşturur. İdempotenttir.
/// </summary>
// KARAR: Mali rol ataması "Admin önerir, Kurul onaylar" (belge, ilke 9) ama ilk kurulumda hiç Kurul üyesi yoktur ve Kurul rolü de
// mali olduğu için onay verecek kimse bulunmaz (kilitlenme). Bu yüzden İLK Kurul üyesi kurulum yapılandırmasından, öneri/onay olmadan
// atanır; bu bilinçli bir istisnadır ve audit'e "RoleAssignedByBootstrap" olarak yazılır. Kurul üyesi bir kez varsa hiçbir şey yapmaz.
// Hesap ŞİFRESİZ ve PendingActivation oluşur (ilk girişte OTP + PIN), tıpkı bootstrap admin gibi.
public sealed class BootstrapBoardSeeder(
    KoopAppDbContext db,
    IOptions<BootstrapBoardOptions> boardOptions,
    IOptions<BootstrapAdminOptions> adminOptions,
    INationalIdProtector protector,
    ILookupNormalizer normalizer,
    IAuditEvents audit,
    ILogger<BootstrapBoardSeeder> logger)
{
    public const string BoardUserName = "kurul";

    /// <summary>
    /// Yapılandırma düzeyinde (veritabanına bakmadan) denetim: Kurul ile Admin aynı TC ya da telefonu paylaşamaz
    /// (Admin mali veriye erişemez; Admin + mali rol aynı kişide birleşemez, ilke 8). Hata mesajı değer içermez.
    /// </summary>
    public static void ValidateConfiguration(BootstrapBoardOptions board, BootstrapAdminOptions admin)
    {
        if (IsEmpty(board))
        {
            return;
        }

        if (!NationalIdValidator.IsValid(board.NationalId) || !TurkishMobileNumber.TryNormalize(board.PhoneNumber, out var phone) || string.IsNullOrWhiteSpace(board.FullName))
        {
            throw new StartupConfigurationException(
                "'Bootstrap:Board' yapılandırması geçersiz: geçerli TC (kontrol haneli), cep telefonu ve ad soyad gerekli.");
        }

        var sameNationalId = !string.IsNullOrWhiteSpace(admin.NationalId) && board.NationalId.Trim() == admin.NationalId.Trim();
        var samePhone = TurkishMobileNumber.TryNormalize(admin.PhoneNumber, out var adminPhone) && adminPhone == phone;
        if (sameNationalId || samePhone)
        {
            throw new StartupConfigurationException(
                "'Bootstrap:Board' ile 'Bootstrap:Admin' aynı TC ya da telefonu kullanamaz: Admin mali veriye erişemez, Kurul üyesi ise mali roldür.");
        }
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var config = boardOptions.Value;
        if (IsEmpty(config))
        {
            return;
        }

        ValidateConfiguration(config, adminOptions.Value);
        TurkishMobileNumber.TryNormalize(config.PhoneNumber, out var phone);

        var boardRole = await db.Roles.SingleOrDefaultAsync(r => r.NormalizedName == normalizer.NormalizeName(Roles.Board), cancellationToken)
                        ?? throw new InvalidOperationException("Yönetim Kurulu rolü bulunamadı; rol seed'i çalışmamış.");

        var hasActiveBoardMember = await (
            from ur in db.UserRoles
            join u in db.Users on ur.UserId equals u.Id
            where ur.RoleId == boardRole.Id && u.IsActive
            select ur.UserId).AnyAsync(cancellationToken);
        if (hasActiveBoardMember)
        {
            logger.LogWarning("'Bootstrap:Board' yapılandırması yok sayıldı: sistemde zaten aktif bir Yönetim Kurulu üyesi var. Yapılandırmayı kaldırabilirsiniz.");
            return;
        }

        var hash = protector.ComputeLookupHash(config.NationalId);
        var normalizedUserName = normalizer.NormalizeName(BoardUserName);
        var existing = await db.Users.AsNoTracking()
            .Where(u => u.NationalIdHash == hash || u.PhoneNumber == phone || u.NormalizedUserName == normalizedUserName)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            var adminRoleIds = await db.Roles.AsNoTracking()
                .Where(r => r.NormalizedName == normalizer.NormalizeName(Roles.Admin)).Select(r => r.Id).ToListAsync(cancellationToken);
            if (await db.UserRoles.AnyAsync(ur => existing.Contains(ur.UserId) && adminRoleIds.Contains(ur.RoleId), cancellationToken))
            {
                throw new StartupConfigurationException(
                    "'Bootstrap:Board' TC/telefonu mevcut bir Admin hesabına ait: Admin ile Kurul üyesi aynı kişi olamaz.");
            }

            // Başka bir hesaba (ör. üye) ait: onu sessizce Kurul yapmak güvenlik kararıdır, otomatik verilmez.
            logger.LogWarning("Bootstrap Kurul üyesi oluşturulmadı: yapılandırılan TC/telefon ya da '{UserName}' kullanıcı adı başka bir hesapta zaten var.", BoardUserName);
            return;
        }

        var user = new ApplicationUser
        {
            UserName = BoardUserName,
            NormalizedUserName = normalizedUserName,
            FullName = config.FullName.Trim(),
            PhoneNumber = phone,
            NationalIdEncrypted = protector.Encrypt(config.NationalId),
            NationalIdHash = hash,
            IsActive = true,
            AccountStatus = AccountStatus.PendingActivation,
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };
        db.Users.Add(user);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = boardRole.Id });
        audit.Record(db, AuditActions.RoleAssignedByBootstrap, AuditEntityTypes.User, user.Id.ToString(), AuditCategory.Technical,
            new { RoleId = boardRole.Id, RoleName = boardRole.Name, Reason = "Kurulum yapılandırmasıyla atandı (ilk Yönetim Kurulu üyesi; öneri/onay akışı atlandı)" });
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Bootstrap Yönetim Kurulu üyesi oluşturuldu (aktivasyon bekliyor).");
    }

    private static bool IsEmpty(BootstrapBoardOptions o)
        => string.IsNullOrWhiteSpace(o.NationalId) && string.IsNullOrWhiteSpace(o.PhoneNumber) && string.IsNullOrWhiteSpace(o.FullName);
}
