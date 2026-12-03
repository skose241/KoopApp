using KoopApp.Api.Authorization;
using KoopApp.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace KoopApp.Api.Infrastructure.Auditing;

/// <summary>
/// Rol izinleri, kullanıcı-rol atamaları veya kullanıcı/rol kayıtları BAŞARIYLA kaydedilince izin önbelleğini temizler;
/// böylece yetki değişikliği (ör. kullanıcı pasifleştirildi) bir dakika beklemeden geçerli olur.
/// Neden SavedChanges: kayıt başarısız olursa önbelleği boşuna temizlemeyiz.
/// </summary>
public sealed class PermissionCacheInvalidationInterceptor(PermissionCache permissionCache) : SaveChangesInterceptor
{
    private bool _pending;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Mark(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Mark(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Flush();
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Flush();
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => _pending = false;

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _pending = false;
        return Task.CompletedTask;
    }

    private void Mark(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        // Yalnızca izni etkileyen değişimler: rol izni, kullanıcı-rol ataması ve kullanıcının IsActive'i.
        // Her kullanıcı güncellemesinde (ör. her başarısız girişte AccessFailedCount) önbelleği silmek tüm kullanıcıların izin
        // sorgusunu tetiklerdi; bir saldırgan yanlış PIN yağdırarak önbelleği sürekli boşaltabilirdi.
        _pending = context.ChangeTracker.Entries().Any(e =>
            e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
            && (e.Entity is IdentityRoleClaim<Guid> or IdentityUserRole<Guid>
                || (e.Entity is ApplicationUser && e.State == EntityState.Modified && e.Property(nameof(ApplicationUser.IsActive)).IsModified)
                || (e.Entity is ApplicationUser && e.State == EntityState.Deleted)));
    }

    private void Flush()
    {
        if (_pending)
        {
            _pending = false;
            permissionCache.Invalidate();
        }
    }
}
