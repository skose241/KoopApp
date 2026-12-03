using FluentValidation;
using KoopApp.Api.Common.Cqrs;
using Microsoft.Extensions.DependencyInjection;

namespace KoopApp.Api.Tests;

public class ValidationDecoratorTests
{
    private sealed record TestCommand(string Name);

    private sealed class TestCommandValidator : AbstractValidator<TestCommand>
    {
        public TestCommandValidator() => RuleFor(x => x.Name).NotEmpty();
    }

    private sealed class CountingHandler : ICommandHandler<TestCommand, string>
    {
        public int CallCount { get; private set; }

        public Task<string> HandleAsync(TestCommand command, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(command.Name);
        }
    }

    [Fact]
    public async Task InvalidInput_ThrowsAndDoesNotRunHandler()
    {
        var inner = new CountingHandler();
        var decorator = new ValidationCommandHandler<TestCommand, string>(inner, [new TestCommandValidator()]);

        await Assert.ThrowsAsync<ValidationException>(
            () => decorator.HandleAsync(new TestCommand(""), CancellationToken.None));

        Assert.Equal(0, inner.CallCount);
    }

    [Fact]
    public async Task ValidInput_RunsHandler()
    {
        var inner = new CountingHandler();
        var decorator = new ValidationCommandHandler<TestCommand, string>(inner, [new TestCommandValidator()]);

        var result = await decorator.HandleAsync(new TestCommand("Ali"), CancellationToken.None);

        Assert.Equal("Ali", result);
        Assert.Equal(1, inner.CallCount);
    }

    [Fact]
    public async Task AddCqrs_RegistersHandlerWrappedWithValidation()
    {
        // Scrutor taraması + decorator zincirinin DI üzerinden gerçekten çalıştığını doğrular.
        var services = new ServiceCollection();
        services.AddCqrs(typeof(ValidationDecoratorTests).Assembly);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<TestCommand, string>>();

        Assert.IsType<ValidationCommandHandler<TestCommand, string>>(handler);
        await Assert.ThrowsAsync<ValidationException>(
            () => handler.HandleAsync(new TestCommand(""), CancellationToken.None));
    }
}
