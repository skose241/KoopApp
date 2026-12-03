using System.Reflection;
using FluentValidation;

namespace KoopApp.Api.Common.Cqrs;

public static class CqrsServiceCollectionExtensions
{
    /// <summary>
    /// Verilen assembly'lerdeki handler ve validator'ları Scrutor ile tarayıp kaydeder,
    /// ardından handler'ların etrafına doğrulama decorator'ını sarar.
    /// Yeni bir özellik eklerken kayıt için ayrıca kod yazmak gerekmez.
    /// </summary>
    public static IServiceCollection AddCqrs(this IServiceCollection services, params Assembly[] assemblies)
    {
        // Açık generic sınıflar (ör. decorator'ların kendisi) taranmaz; yalnızca somut handler/validator'lar.
        services.Scan(scan => scan
            .FromAssemblies(assemblies)
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)).Where(t => !t.IsGenericTypeDefinition), publicOnly: false)
                .AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)).Where(t => !t.IsGenericTypeDefinition), publicOnly: false)
                .AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IValidator<>)).Where(t => !t.IsGenericTypeDefinition), publicOnly: false)
                .AsImplementedInterfaces().WithScopedLifetime());

        // Sıra önemli: decorator'lar tarama bittikten SONRA sarılır. TryDecorate: henüz hiç komut handler'ı yokken de hata vermez.
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(ValidationCommandHandler<,>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(ValidationQueryHandler<,>));

        return services;
    }
}
