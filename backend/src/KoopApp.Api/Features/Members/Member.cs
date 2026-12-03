using KoopApp.Api.Identity;
using KoopApp.Api.Infrastructure.Auditing;

namespace KoopApp.Api.Features.Members;

/// <summary>Kooperatif üyesi (çiftçi). Giriş yapan hesap <see cref="User"/> ile 1:1 bağlıdır.</summary>
public class Member : IAuditable
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>Kooperatifin kendi üye numarası (ör. CFT-001). Benzersiz; Excel içe aktarmada eşleştirme anahtarı.</summary>
    public string MemberCode { get; set; } = string.Empty;

    /// <summary>TC kimlik no, Data Protection ile şifreli. Audit'e ASLA yazılmaz (KVKK).</summary>
    [AuditIgnore]
    public string NationalIdEncrypted { get; set; } = string.Empty;

    /// <summary>TC'nin HMAC-SHA256 arama hash'i (benzersiz indeks). Audit'e yazılmaz.</summary>
    [AuditIgnore]
    public string NationalIdHash { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    /// <summary>E.164: +905xxxxxxxxx. OTP bu numaraya gider.</summary>
    public string PhoneNumber { get; set; } = string.Empty;

    public string Neighborhood { get; set; } = string.Empty;

    /// <summary>Üyelik pasifleştirme (ApplicationUser.IsActive'den ayrı kayıt: üyelik durumu, hesap durumu değil).</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;

    public Guid UserId { get; set; }

    public ApplicationUser? User { get; set; }

    public AuditCategory AuditCategory => AuditCategory.Technical;
}

/// <summary>
/// Sisteme geçişteki açılış bakiyesi: üyenin kooperatife önceki dönemden devreden borcu.
/// </summary>
// Faz 3'teki aylık hakediş bunu, <see cref="AsOfPeriod"/> ayının hakedişinde "önceki aydan devir" kalemi olarak kullanacak
// (docs/ornek-veri-analizi.md hakediş formülü). Yalnızca üye İLK oluşturulurken yazılır; sonraki yüklemelerde değişmez,
// çünkü o tarihten sonra bakiye hakediş devirleriyle ilerler — Excel'i tekrar yüklemek mali kaydı ezmemeli.
public class MemberOpeningBalance : IAuditable
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid MemberId { get; init; }

    /// <summary>Pozitif = üyenin kooperatife borcu. decimal / numeric(18,2).</summary>
    public decimal Amount { get; init; }

    /// <summary>
    /// Devrin girildiği dönem (ayın ilk günü olarak saklanır; yalnızca yıl-ay anlamlıdır): bu bakiyenin düşüleceği ilk hakediş ayı.
    /// İçe aktarmada parametre olarak verilir (ör. 2026-11).
    /// </summary>
    public DateOnly AsOfPeriod { get; init; }

    /// <summary>Kaydın kaynağı (ör. "ExcelImport").</summary>
    public string Source { get; init; } = string.Empty;

    public AuditCategory AuditCategory => AuditCategory.Financial;
}
