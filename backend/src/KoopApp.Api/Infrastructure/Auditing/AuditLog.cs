namespace KoopApp.Api.Infrastructure.Auditing;

/// <summary>
/// Değiştirilemez işlem kaydı. Yalnızca eklenir; UPDATE/DELETE/TRUNCATE veritabanı tetikleyicisiyle engellenir
/// (bkz. migration). Kodda bu kaydı güncelleyen/silen bir yol bulunmaz ve bulunmamalıdır.
/// Kullanıcılara yabancı anahtar YOKTUR: kullanıcı silinse bile geçmiş kayıt kalmalıdır.
/// </summary>
public class AuditLog
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public DateTime OccurredAtUtc { get; init; }

    /// <summary>İşlemi yapan kişi; null = sistem (seed, arka plan işi).</summary>
    public Guid? ActorUserId { get; init; }

    /// <summary>Çalışan çiftçi adına işlem yaptıysa o çiftçi; yoksa null.</summary>
    public Guid? OnBehalfOfUserId { get; init; }

    /// <summary>Created / Updated / Deleted ya da özel eylem adı.</summary>
    public required string Action { get; init; }
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }

    /// <summary>jsonb. Güncellemede yalnızca değişen alanların eski değerleri.</summary>
    public string? OldValues { get; init; }

    /// <summary>jsonb. Eklemede tüm alanlar, güncellemede yalnızca değişen alanların yeni değerleri.</summary>
    public string? NewValues { get; init; }

    public AuditCategory Category { get; init; }
}

/// <summary>Özel olaylarda (IAuditEvents) kullanılan varlık adları; interceptor'ın yazdığı CLR tür adlarıyla AYNI olmalı (tek ad).</summary>
public static class AuditEntityTypes
{
    public const string User = "ApplicationUser";
    public const string RoleProposal = "RoleAssignmentProposal";
}

public static class AuditActions
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";

    // Süt/fiyat (Faz 2; Financial). Tekil Created/Updated kayıtlarına ek olarak GEREKÇEYİ ve eski/yeni değeri tek yerde taşıyan özel olaylar.
    public const string MilkRecordCorrected = "MilkRecordCorrected";
    public const string MilkRecordDeleted = "MilkRecordDeleted";
    public const string MilkImported = "MilkImported";
    public const string PricesImported = "PricesImported";

    /// <summary>Üye Excel içe aktarma özeti (özel olay; bkz. IAuditEvents).</summary>
    public const string MembersImported = "MembersImported";

    // Kimlik doğrulama olayları (özel eylem; Technical). Değerlere TC/şifre/OTP/token ASLA yazılmaz.
    public const string ActivationCompleted = "ActivationCompleted";
    public const string LoginSucceeded = "LoginSucceeded";
    public const string LoginFailed = "LoginFailed";
    public const string AccountLocked = "AccountLocked";
    public const string PasswordReset = "PasswordReset";
    public const string RefreshTokenReuseDetected = "RefreshTokenReuseDetected";
    public const string Logout = "Logout";

    /// <summary>Ardışık kilitlemeler nedeniyle PIN geçersiz kılındı (OTP ile sıfırlama gerekir).</summary>
    public const string PinInvalidated = "PinInvalidated";

    // Kullanıcı/rol yönetimi (Technical). Değerlere TC/telefon/ad ASLA yazılmaz; yalnızca kimlikler (Guid) ve rol adı.
    public const string StaffAccountCreated = "StaffAccountCreated";
    public const string RoleAssigned = "RoleAssigned";

    /// <summary>İlk Kurul üyesinin kurulum yapılandırmasıyla (öneri/onay olmadan) atanması.</summary>
    public const string RoleAssignedByBootstrap = "RoleAssignedByBootstrap";
    public const string RoleRemoved = "RoleRemoved";
    public const string RoleProposed = "RoleProposed";
    public const string RoleProposalApproved = "RoleProposalApproved";
    public const string RoleProposalRejected = "RoleProposalRejected";
    public const string RoleProposalWithdrawn = "RoleProposalWithdrawn";
    public const string UserDeactivated = "UserDeactivated";
    public const string UserActivated = "UserActivated";

    /// <summary>Telefon değişikliği başlatıldı (yeni telefona kod gitti). Telefon değeri yazılmaz.</summary>
    public const string PhoneChangeStarted = "PhoneChangeStarted";

    /// <summary>Telefon değişti. Yalnızca "değişti" bilgisi; eski/yeni numara yazılmaz (KVKK).</summary>
    public const string PhoneChanged = "PhoneChanged";
}
