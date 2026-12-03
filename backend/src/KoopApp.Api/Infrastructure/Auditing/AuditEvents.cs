using System.Text.Json;
using KoopApp.Api.Authorization;
using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Infrastructure.Auditing;

/// <summary>
/// Varlık değişimi olmayan, kendi adı olan olayları (ör. "MembersImported") audit'e yazar.
/// </summary>
// Neden ayrı yol: interceptor yalnızca varlık Ekle/Güncelle/Sil'i otomatik yazar; "içe aktarma özeti" gibi tek bir
// anlamlı olay için özel Action adı gerekir. Kayıt çağıranın DbContext'ine EKLENİR, kaydetme çağıranın SaveChanges'ine
// bırakılır: olay ile asıl değişiklik aynı transaction'da yazılır (biri olmadan diğeri olmaz).
public interface IAuditEvents
{
    /// <param name="values">jsonb olarak NewValues'a yazılır. Hassas veri (TC vb.) KOYMAYIN.</param>
    void Record(DbContext db, string action, string entityType, string entityId, AuditCategory category, object? values);
}

public sealed class AuditEvents(ICurrentUser currentUser, IActingOnBehalfOf onBehalfOf) : IAuditEvents
{
    public void Record(DbContext db, string action, string entityType, string entityId, AuditCategory category, object? values)
        => db.Add(new AuditLog
        {
            OccurredAtUtc = DateTime.UtcNow,
            ActorUserId = currentUser.UserId,
            OnBehalfOfUserId = onBehalfOf.UserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            NewValues = values is null ? null : JsonSerializer.Serialize(values),
            Category = category,
        });
}
