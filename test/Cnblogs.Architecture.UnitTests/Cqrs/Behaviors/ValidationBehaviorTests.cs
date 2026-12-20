using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.UnitTests.Cqrs.FakeObjects;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Behaviors;

public class ValidationBehaviorTests
{
    [Fact]
    public async Task ValidationBehavior_ValidationFailed_ReturnObjectAsync()
    {
        // Arrange
        var error = new ValidationError("failed", "parameter");
        var request = new FakeQuery<FakeResponse>(() => error);
        var behavior = new ValidationBehavior<FakeQuery<FakeResponse>, FakeResponse>(
            NullLogger<ValidationBehavior<FakeQuery<FakeResponse>, FakeResponse>>.Instance);

        // Act
        var result = await behavior.Handle(request, _ => Task.FromResult(new FakeResponse()), CancellationToken.None);

        // Assert
        var errors = new ValidationErrors { error };
        Assert.Equivalent(new { IsValidationError = true, ValidationErrors = errors }, result);
    }

    [Fact]
    public async Task ValidationBehavior_ValidationSuccess_ReturnNextAsync()
    {
        // Arrange
        var request = new FakeQuery<FakeResponse>(() => null);
        var behavior = new ValidationBehavior<FakeQuery<FakeResponse>, FakeResponse>(
            NullLogger<ValidationBehavior<FakeQuery<FakeResponse>, FakeResponse>>.Instance);

        // Act
        var result = await behavior.Handle(request, _ => Task.FromResult(new FakeResponse()), CancellationToken.None);

        // Assert
        Assert.Equivalent(new { IsValidationError = false, ValidationErrors = new ValidationErrors() }, result);
    }

    [Fact]
    public async Task Handle_ResponseIsNotValidationResponse_ValidationPassed_ReturnsNextAsync()
    {
        // Arrange
        var request = new FakeQuery<string>(() => null);
        var behavior = new ValidationBehavior<FakeQuery<string>, string>(
            NullLogger<ValidationBehavior<FakeQuery<string>, string>>.Instance);

        // Act
        var result = await behavior.Handle(request, _ => Task.FromResult("the view"), CancellationToken.None);

        // Assert
        Assert.Equal("the view", result);
    }

    [Fact]
    public async Task Handle_ResponseIsNotValidationResponse_ValidationFailed_ThrowsAsync()
    {
        // Arrange
        var error = new ValidationError("failed", "parameter");
        var request = new FakeQuery<string>(() => error);
        var behavior = new ValidationBehavior<FakeQuery<string>, string>(
            NullLogger<ValidationBehavior<FakeQuery<string>, string>>.Instance);

        // Act
        var exception = await Assert.ThrowsAsync<RequestValidationException>(() => behavior.Handle(
            request,
            _ => Task.FromResult("the view"),
            CancellationToken.None));

        // Assert — the response can not carry the errors, they are reported by the exception instead.
        Assert.Equal("failed", exception.Message);
        Assert.True(exception.Response.IsValidationError);
        Assert.Equal(new ValidationErrors { error }, exception.Response.ValidationErrors);
    }

    [Fact]
    public async Task Send_ValidatableQuery_ValidationFailed_ThrowsAsync()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCqrs(typeof(FakeStringQueryHandler).Assembly);
        using var provider = services.BuildServiceProvider();
        var mediator = provider.GetRequiredService<IMediator>();

        // Act
        var exception = await Assert.ThrowsAsync<RequestValidationException>(()
            => mediator.Send(new FakeQuery<string>(() => new ValidationError("failed", "parameter"))));

        // Assert — the pipeline validates the request, it used to be skipped because its response is not an IValidationResponse.
        Assert.Equal("failed", exception.Message);
    }

    [Fact]
    public async Task Send_ValidatableQuery_ValidationPassed_ReturnsHandlerResultAsync()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCqrs(typeof(FakeStringQueryHandler).Assembly);
        using var provider = services.BuildServiceProvider();
        var mediator = provider.GetRequiredService<IMediator>();

        // Act
        var result = await mediator.Send(new FakeQuery<string>(() => null));

        // Assert
        Assert.Equal("the view", result);
    }

    [Fact]
    public async Task Send_InvalidValidatableQuery_CacheConfigured_CacheNotTouchedAsync()
    {
        // Arrange
        var cache = Substitute.For<ICacheProvider>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCqrs(typeof(FakeStringQueryHandler).Assembly).AddHybridQueryCache();
        services.AddScoped(_ => cache);
        using var provider = services.BuildServiceProvider();
        var mediator = provider.GetRequiredService<IMediator>();
        var request = new FakeQuery<string>(() => new ValidationError("failed", "parameter"))
        {
            LocalCacheBehavior = CacheBehavior.UpdateCacheIfMiss,
            LocalExpires = TimeSpan.FromSeconds(1),
            RemoteCacheBehavior = CacheBehavior.DisabledCache
        };

        // Act
        await Assert.ThrowsAsync<RequestValidationException>(() => mediator.Send(request));

        // Assert — validation runs before the cache, an invalid request writes nothing into it.
        await cache.DidNotReceiveWithAnyArgs()
            .GetOrCreateAsync(
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, ValueTask<string>>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<string[]?>(),
                Arg.Any<CancellationToken>());
    }
}
