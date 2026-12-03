using Microsoft.Extensions.Primitives;

namespace KoopApp.Api.Authorization;

/// <summary>
/// İzin önbelleğinin toplu geçersiz kılma anahtarı (singleton). Önbellek girdileri buradan aldıkları token'a bağlanır;
/// Invalidate() çağrılınca hepsi birden düşer.
/// Neden ayrı sınıf: SaveChanges interceptor'ı bunu kullanır ve IPermissionService'e (DbContext'e bağlı) bağımlı olamaz (döngü olurdu).
/// </summary>
public sealed class PermissionCache
{
    private CancellationTokenSource _source = new();

    public IChangeToken GetToken() => new CancellationChangeToken(Volatile.Read(ref _source).Token);

    public void Invalidate()
    {
        var old = Interlocked.Exchange(ref _source, new CancellationTokenSource());
        old.Cancel();
        old.Dispose();
    }
}
