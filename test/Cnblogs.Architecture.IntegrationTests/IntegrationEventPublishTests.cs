using System.Collections.Concurrent;
using System.Diagnostics;
using Cnblogs.Architecture.Ddd.EventBus.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Payloads;
using Cnblogs.Architecture.TestIntegrationEvents;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Cnblogs.Architecture.IntegrationTests;

public class IntegrationEventPublishTests
{
    [Fact]
    public async Task EventBus_PublishEvent_SuccessAsync()
    {
        // Arrange
        const string data = "hello";
        await using var builder = CreateBuilder(out var eventBusMock);
        var probe = new PublishProbe();
        probe.MakeAvailable();
        probe.Configure(eventBusMock);

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(
            "/api/v1/strings",
            new CreatePayload(false, data));
        await WaitUntilAsync(() => probe.PublishedCount == 1);

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        var published = Assert.Single(probe.PublishedEvents);
        Assert.Equal(data, Assert.IsType<TestIntegrationEvent>(published).Message);
    }

    [Fact]
    public async Task EventBus_Downgrading_DowngradeAsync()
    {
        // Arrange — the provider keeps failing, the first failure downgrades the publisher to its downgraded interval.
        const string data = "hello";
        await using var builder = CreateBuilder(
            out var eventBusMock,
            o =>
            {
                o.FailureCountBeforeDowngrade = 1;
                o.DowngradeInterval = 4000;
            });
        var probe = new PublishProbe();
        probe.Configure(eventBusMock);

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(
            "/api/v1/strings",
            new CreatePayload(false, data));
        await WaitUntilAsync(() => probe.AttemptCount == 3, TimeSpan.FromSeconds(20));

        // Assert — the downgrade restarts the clock, so every attempt after the first one comes one downgraded interval
        // after the one before, whatever the moment the event arrived at. Without the downgrade they would be one normal
        // interval (about one second) apart.
        Assert.True(response.IsSuccessStatusCode);
        foreach (var (first, second) in new[] { (0, 1), (1, 2) })
        {
            var gap = probe.GetElapsedBetweenAttempts(first, second);
            Assert.True(gap >= TimeSpan.FromMilliseconds(2500), $"Attempt {second + 1} came {gap} after attempt {first + 1}.");
        }

        Assert.Empty(probe.PublishedEvents);
    }

    [Fact]
    public async Task EventBus_MaximumBufferSizeReached_ThrowAsync()
    {
        // Arrange — the application runs like in production in this test suite, so the exception is not turned into an
        // error page and reaches the test client as-is.
        const string data = "hello";
        await using var builder = CreateBuilder(
            out var eventBusMock,
            o =>
            {
                o.MaximumBufferSize = 1;
                o.FailureCountBeforeDowngrade = 1;
                o.DowngradeInterval = 3000;
            });
        eventBusMock.PublishAsync(Arg.Any<string>(), Arg.Any<IntegrationEvent>())
            .ThrowsAsync(new InvalidOperationException());
        var client = builder.CreateClient();
        await client.PostAsJsonAsync(
            "/api/v1/strings",
            new CreatePayload(false, data));

        // Act
        var act = () => client.PostAsJsonAsync("/api/v1/strings", new CreatePayload(false, data));

        // Assert — publishing fails, so the first event is still in the buffer and the second one does not fit in.
        await Assert.ThrowsAsync<EventBufferOverflowException>(act);
    }

    [Fact]
    public async Task EventBus_MaximumBatchSize_OneEventPerCycleAsync()
    {
        // Arrange
        const string data = "hello";
        await using var builder = CreateBuilder(out var eventBusMock, o => o.MaximumBatchSize = 1);
        var probe = new PublishProbe();
        probe.MakeAvailable();
        probe.Configure(eventBusMock);
        var client = builder.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            // put 3 events
            await client.PostAsJsonAsync("/api/v1/strings", new CreatePayload(false, data));
        }

        // Act
        await WaitUntilAsync(() => probe.PublishedCount == 3);

        // Assert — one event leaves per cycle, so two normal intervals (about two seconds) lie between the first and the
        // last one. Without the limit all three would leave together in the first cycle.
        var span = probe.GetElapsedBetweenPublished(0, 2);
        Assert.True(span >= TimeSpan.FromMilliseconds(500), $"All events left within {span}.");
    }

    [Fact]
    public async Task EventBus_DowngradeThenRecover_RecoverAsync()
    {
        // Arrange — like a business container that is up before its Dapr sidecar: the first attempt fails and downgrades
        // the publisher, while the event waits in the buffer. Waiting for the attempt itself instead of a fixed delay
        // guarantees the provider keeps failing until the downgrade happened.
        const string data = "hello";
        await using var builder = CreateBuilder(
            out var eventBusMock,
            o =>
            {
                o.FailureCountBeforeDowngrade = 1;
                o.DowngradeInterval = 6000;
            });
        var probe = new PublishProbe();
        probe.Configure(eventBusMock);
        var client = builder.CreateClient();
        await client.PostAsJsonAsync("/api/v1/strings", new CreatePayload(false, data));
        await WaitUntilAsync(() => probe.AttemptCount == 1);

        // Act — the sidecar becomes reachable: the buffered events leave on the next downgraded turn, then the publisher
        // is back on its normal interval, so an event raised afterwards leaves within a few one-second cycles instead of
        // waiting for the next downgraded turn, which is six seconds away.
        probe.MakeAvailable();
        await client.PostAsJsonAsync("/api/v1/strings", new CreatePayload(false, data));
        await WaitUntilAsync(() => probe.PublishedCount == 2);
        await client.PostAsJsonAsync("/api/v1/strings", new CreatePayload(false, data));
        await WaitUntilAsync(() => probe.PublishedCount == 3, TimeSpan.FromSeconds(4));

        // Assert
        Assert.Equal(3, probe.PublishedEvents.Length);
        Assert.All(
            probe.PublishedEvents,
            e => Assert.Equal(data, Assert.IsType<TestIntegrationEvent>(e).Message));
    }

    private static WebApplicationFactory<Program> CreateBuilder(
        out IEventBusProvider eventBus,
        Action<EventBusOptions>? configure = null)
    {
        var eventBusMock = Substitute.For<IEventBusProvider>();
        eventBus = eventBusMock;
        return new WebApplicationFactory<Program>().WithWebHostBuilder(
            b => b.ConfigureServices(
                services =>
                {
                    services.RemoveAll<IEventBusProvider>();
                    services.AddScoped<IEventBusProvider>(_ => eventBusMock);
                    if (configure != null)
                    {
                        services.Configure(configure);
                    }
                }));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        // The publisher only acts on an interval, and on a long one while downgraded, so allow for more than one missed turn.
        timeout ??= TimeSpan.FromSeconds(15);
        var deadline = DateTime.UtcNow.Add(timeout.Value);
        while (condition() == false)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The condition was not met within {timeout}.");
            }

            await Task.Delay(50);
        }
    }

    /// <summary>
    ///     Stands in for the Dapr sidecar: records every publish attempt and can be switched from failing to working,
    ///     the way the sidecar becomes reachable once it finished starting.
    /// </summary>
    private sealed class PublishProbe
    {
        private readonly ConcurrentQueue<long> _attempts = new();
        private readonly ConcurrentQueue<(long Timestamp, IntegrationEvent Event)> _published = new();
        private volatile bool _isAvailable;

        public int AttemptCount => _attempts.Count;

        public int PublishedCount => _published.Count;

        public IntegrationEvent[] PublishedEvents => _published.Select(x => x.Event).ToArray();

        public void Configure(IEventBusProvider eventBus)
        {
            eventBus.PublishAsync(Arg.Any<string>(), Arg.Any<IntegrationEvent>())
                .Returns(call =>
                {
                    _attempts.Enqueue(Stopwatch.GetTimestamp());
                    if (_isAvailable == false)
                    {
                        throw new InvalidOperationException("The sidecar is not reachable.");
                    }

                    _published.Enqueue((Stopwatch.GetTimestamp(), call.ArgAt<IntegrationEvent>(1)));
                    return Task.CompletedTask;
                });
        }

        public void MakeAvailable()
        {
            _isAvailable = true;
        }

        public TimeSpan GetElapsedBetweenAttempts(int first, int second)
        {
            var timestamps = _attempts.ToArray();
            return Stopwatch.GetElapsedTime(timestamps[first], timestamps[second]);
        }

        public TimeSpan GetElapsedBetweenPublished(int first, int second)
        {
            var timestamps = _published.Select(x => x.Timestamp).ToArray();
            return Stopwatch.GetElapsedTime(timestamps[first], timestamps[second]);
        }
    }
}
