using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace KoopApp.Api.Infrastructure.Auditing;

/// <summary>
/// SaveChanges sırasında denetlenen varlıkların değişimini AuditLog olarak AYNI işlemde (transaction) yazar:
/// değişiklik kaydedilirse audit de kaydedilir, geri alınırsa o da geri alınır.
/// Denetlenenler: IAuditable varlıklar + Identity'nin kullanıcı-rol atamaları ve rol izin (claim) kayıtları.
/// </summary>
public sealed class AuditSaveChangesInterceptor(IServiceProvider services) : SaveChangesInterceptor
{
    // Identity'nin kendi alanları: hash/damga değerleri audit'e yazılmaz. Parola hash'i sızarsa audit tablosu da saldırı hedefi olur.
    // AccessFailedCount/LockoutEnd: her yanlış şifrede değişir (gürültü); anlamlı olay ayrıca özel eylem olarak (AccountLocked...) yazılır.
    // Kendi alanlarımız için [AuditIgnore] kullanılır (ör. ileride TC no).
    private static readonly HashSet<string> AlwaysIgnoredProperties =
        ["PasswordHash", "SecurityStamp", "ConcurrencyStamp", "AccessFailedCount", "LockoutEnd"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        AddAuditEntries(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        AddAuditEntries(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void AddAuditEntries(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        context.ChangeTracker.DetectChanges();

        // Kimlik bilgileri tembel çözülür (DbContext oluşturulurken döngü olmasın diye); arka plan işinde kullanıcı yoktur -> null = sistem.
        var actor = services.GetService<ICurrentUser>()?.UserId;
        var onBehalfOf = services.GetService<IActingOnBehalfOf>()?.UserId;
        var now = (services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow().UtcDateTime;

        // Listeyi önce kopyala: döngüde AuditLog eklemek izleyiciyi değiştirir.
        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (!TryDescribe(entry, out var entityType, out var entityId, out var category))
            {
                continue;
            }

            var (action, oldValues, newValues) = entry.State switch
            {
                EntityState.Added => (AuditActions.Created, null, Collect(entry, current: true, onlyChanged: false)),
                EntityState.Deleted => (AuditActions.Deleted, Collect(entry, current: false, onlyChanged: false), null),
                _ => (AuditActions.Updated, Collect(entry, current: false, onlyChanged: true), Collect(entry, current: true, onlyChanged: true)),
            };

            // Yalnızca yok sayılan alanlar değiştiyse (ör. güvenlik damgası) kaydedilecek bir şey yoktur.
            if (entry.State == EntityState.Modified && newValues!.Count == 0)
            {
                continue;
            }

            context.Add(new AuditLog
            {
                OccurredAtUtc = now,
                ActorUserId = actor,
                OnBehalfOfUserId = onBehalfOf,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                OldValues = oldValues is null ? null : JsonSerializer.Serialize(oldValues, JsonOptions),
                NewValues = newValues is null ? null : JsonSerializer.Serialize(newValues, JsonOptions),
                Category = category,
            });
        }
    }

    private static bool TryDescribe(EntityEntry entry, out string entityType, out string entityId, out AuditCategory category)
    {
        switch (entry.Entity)
        {
            case IAuditable auditable:
                entityType = entry.Metadata.ClrType.Name;
                entityId = KeyOf(entry);
                category = auditable.AuditCategory;
                return true;

            // Identity'nin kendi tipleri IAuditable taşıyamaz; rol-izin ve kullanıcı-rol değişimleri teknik kayıt olarak yazılır.
            case IdentityRoleClaim<Guid> claim:
                entityType = "RoleClaim";
                // Anahtar (int) kayıt anında henüz yoktur; bu yüzden rol + izin ile tanımlanır (daha anlamlı da).
                entityId = $"{claim.RoleId}/{claim.ClaimType}/{claim.ClaimValue}";
                category = AuditCategory.Technical;
                return true;

            case IdentityUserRole<Guid> userRole:
                entityType = "UserRole";
                entityId = $"{userRole.UserId}/{userRole.RoleId}";
                category = AuditCategory.Technical;
                return true;

            default:
                entityType = entityId = string.Empty;
                category = default;
                return false;
        }
    }

    private static string KeyOf(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey()!;
        var parts = key.Properties.Select(p =>
        {
            var property = entry.Property(p.Name);
            if (property.IsTemporary)
            {
                throw new InvalidOperationException(
                    $"{entry.Metadata.ClrType.Name} denetlenen bir varlıktır ve birincil anahtarı veritabanı tarafından üretiliyor; " +
                    "denetlenen varlıklarda anahtar istemcide üretilen Guid olmalıdır.");
            }

            return Convert.ToString(property.CurrentValue, System.Globalization.CultureInfo.InvariantCulture);
        });
        return string.Join("/", parts);
    }

    private static Dictionary<string, object?> Collect(EntityEntry entry, bool current, bool onlyChanged)
    {
        var values = new Dictionary<string, object?>();
        foreach (var property in entry.Properties)
        {
            if (IsIgnored(property.Metadata))
            {
                continue;
            }

            if (onlyChanged &&
                (!property.IsModified || Equals(property.OriginalValue, property.CurrentValue)))
            {
                continue;
            }

            // Kişisel veri: değer yerine işaret. Güncellemede yalnızca gerçekten değişen alan listelenir ("hangi alan değişti" bilgisi kalır).
            values[property.Metadata.Name] = IsMasked(property.Metadata)
                ? (onlyChanged ? MaskedChanged : MaskedPersonalData)
                : current ? property.CurrentValue : property.OriginalValue;
        }

        return values;
    }

    public const string MaskedChanged = "<değişti>";
    public const string MaskedPersonalData = "<kişisel veri>";

    // ApplicationUser'ın kişisel alanları Identity taban sınıfından geldiği için öznitelik taşıyamaz; adla belirlenir.
    private static readonly HashSet<string> MaskedUserProperties =
        [nameof(ApplicationUser.UserName), nameof(ApplicationUser.NormalizedUserName), nameof(ApplicationUser.Email),
         nameof(ApplicationUser.NormalizedEmail), nameof(ApplicationUser.PhoneNumber)];

    private static bool IsMasked(Microsoft.EntityFrameworkCore.Metadata.IProperty property)
        => property.PropertyInfo?.GetCustomAttribute<AuditMaskedAttribute>() is not null
           || (property.DeclaringType.ClrType == typeof(ApplicationUser) && MaskedUserProperties.Contains(property.Name));

    private static bool IsIgnored(Microsoft.EntityFrameworkCore.Metadata.IProperty property)
        => AlwaysIgnoredProperties.Contains(property.Name)
           || property.PropertyInfo?.GetCustomAttribute<AuditIgnoreAttribute>() is not null;
}
