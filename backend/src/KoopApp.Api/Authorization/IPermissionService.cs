namespace KoopApp.Api.Authorization;

public interface IPermissionService
{
    /// <summary>Kullanıcının efektif izinleri: tüm rollerinin izinlerinin birleşimi. Pasif/bilinmeyen kullanıcı için boş küme.</summary>
    Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken);

    /// <summary>Önbelleği tamamen temizler. Rol izinleri/atamaları değiştiğinde kullanılır (SaveChanges interceptor bunu otomatik çağırır).</summary>
    void InvalidateAll();
}
