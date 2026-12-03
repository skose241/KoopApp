namespace KoopApp.Api.Common.Cqrs;

// Kendi minimal CQRS altyapımız (MediatR kullanılmıyor).
// Komut = durum değiştirir, Sorgu = yalnızca okur. Ayrım, ileride farklı kurallar
// (ör. komutlara denetim kaydı, sorgulara önbellek) eklemeyi kolaylaştırır.

/// <summary>Durum değiştiren işlemin (komut) işleyicisi.</summary>
public interface ICommandHandler<in TCommand, TResult>
{
    Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken);
}

/// <summary>Yalnızca veri okuyan işlemin (sorgu) işleyicisi.</summary>
public interface IQueryHandler<in TQuery, TResult>
{
    Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken);
}
