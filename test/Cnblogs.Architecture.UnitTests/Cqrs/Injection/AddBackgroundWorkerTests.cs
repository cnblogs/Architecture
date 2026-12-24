using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Injection;

public class AddBackgroundWorkerTests
{
    [Fact]
    public void AddBackgroundWorker_NotCalled_WorkerNotRegistered()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddCqrs();

        // Assert
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IBackgroundWorker));
    }

    [Fact]
    public void AddBackgroundWorker_Called_WorkerAndHostedServiceRegistered()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        services.AddCqrs().AddBackgroundWorker();
        using var sp = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

        // Assert
        Assert.IsType<InMemoryBackgroundWorker>(sp.GetRequiredService<IBackgroundWorker>());
        Assert.Single(sp.GetServices<IHostedService>().OfType<BackgroundWorkerHostedService>());
    }

    [Fact]
    public void AddBackgroundWorker_CalledTwice_RegisteredOnce()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        services.AddCqrs().AddBackgroundWorker().AddBackgroundWorker();

        // Assert
        Assert.Equal(1, services.Count(d => d.ServiceType == typeof(InMemoryBackgroundWorker)));
        Assert.Equal(1, services.Count(d => d.ServiceType == typeof(IBackgroundWorker)));
        Assert.Equal(
            1,
            services.Count(d => d.ServiceType == typeof(IHostedService)
                                && d.ImplementationType == typeof(BackgroundWorkerHostedService)));
    }

    [Fact]
    public void AddBackgroundWorker_OptionsConfigured_OptionsApplied()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddCqrs().AddBackgroundWorker(o =>
        {
            o.Capacity = 5;
            o.Retention = TimeSpan.FromMinutes(1);
        });
        using var sp = services.BuildServiceProvider();

        // Assert
        var options = sp.GetRequiredService<IOptions<BackgroundWorkerOptions>>().Value;
        Assert.Equal(5, options.Capacity);
        Assert.Equal(TimeSpan.FromMinutes(1), options.Retention);
    }

    [Fact]
    public async Task AddBackgroundWorker_TimeProviderRegistered_WorkerUsesItAsync()
    {
        // Arrange
        var clock = new TestTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);

        // Act
        services.AddCqrs().AddBackgroundWorker();
        using var sp = services.BuildServiceProvider();
        var worker = sp.GetRequiredService<IBackgroundWorker>();
        await worker.EnqueueAsync(new FakeVoidBackgroundRequest(1), "key");

        // Assert
        Assert.Equal(clock.GetUtcNow(), worker.GetJob("key")?.EnqueuedAt);
    }
}
