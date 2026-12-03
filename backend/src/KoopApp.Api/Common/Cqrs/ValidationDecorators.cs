using FluentValidation;

namespace KoopApp.Api.Common.Cqrs;

// Doğrulama decorator'ları: gerçek handler'ı sarar ve ondan ÖNCE çalışır.
// Neden decorator: her handler'a doğrulama kodu yazmak yerine kural tek yerde durur;
// geçersiz girdi handler'a hiç ulaşmaz. Kayıt AddCqrs içinde Scrutor ile yapılır.

internal static class ValidationRunner
{
    public static async Task ValidateAsync<T>(
        IEnumerable<IValidator<T>> validators, T instance, CancellationToken cancellationToken)
    {
        var context = new ValidationContext<T>(instance);
        var failures = new List<FluentValidation.Results.ValidationFailure>();

        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(context, cancellationToken);
            failures.AddRange(result.Errors);
        }

        // Hata fırlatılır; GlobalExceptionHandler bunu 400 ProblemDetails'e çevirir.
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
    }
}

public sealed class ValidationCommandHandler<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    IEnumerable<IValidator<TCommand>> validators) : ICommandHandler<TCommand, TResult>
{
    public async Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken)
    {
        await ValidationRunner.ValidateAsync(validators, command, cancellationToken);
        return await inner.HandleAsync(command, cancellationToken);
    }
}

public sealed class ValidationQueryHandler<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner,
    IEnumerable<IValidator<TQuery>> validators) : IQueryHandler<TQuery, TResult>
{
    public async Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken)
    {
        await ValidationRunner.ValidateAsync(validators, query, cancellationToken);
        return await inner.HandleAsync(query, cancellationToken);
    }
}
