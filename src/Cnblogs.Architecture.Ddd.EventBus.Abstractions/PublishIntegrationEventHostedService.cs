using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.Ddd.EventBus.Abstractions;

/// <summary>
///     The hosted service for publishing integration event at background.
/// </summary>
public sealed partial class PublishIntegrationEventHostedService : BackgroundService
{
    private readonly EventBusOptions _options;
    private readonly IServiceProvider _serviceProvider;
    private readonly IEventBuffer _eventBuffer;
    private readonly ILogger<PublishIntegrationEventHostedService> _logger;

    /// <summary>
    ///     Create a <see cref="PublishIntegrationEventHostedService"/>.
    /// </summary>
    /// <param name="options">The event bus options.</param>
    /// <param name="serviceProvider">The service provider.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="eventBuffer">The buffer for integration events.</param>
    public PublishIntegrationEventHostedService(
        IOptions<EventBusOptions> options,
        IServiceProvider serviceProvider,
        ILogger<PublishIntegrationEventHostedService> logger,
        IEventBuffer eventBuffer)
    {
        _options = options.Value;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _eventBuffer = eventBuffer;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogIntegrationEventPublisherStarted();
        var watch = new Stopwatch();
        var failureCounter = 0;
        var successCounter = 0;
        var normalInterval = TimeSpan.FromMilliseconds(_options.Interval);
        var downgradedInterval = TimeSpan.FromMilliseconds(_options.DowngradeInterval);

        // The downgraded timer is created when the downgrade happens. Check its interval here, so that an invalid one
        // fails the service on start the way an invalid Interval does, instead of failing at the downgrade.
        if (downgradedInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(EventBusOptions.DowngradeInterval),
                downgradedInterval,
                "The downgraded interval must be greater than zero.");
        }

        // A timer starts when it is created, so every attempt after a downgrade or a recovery comes one interval after
        // the switch. A timer created at start would fire at its next tick instead, which can be right away.
        var currentTimer = new PeriodicTimer(normalInterval);
        var downgraded = false;
        try
        {
            while (await currentTimer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    watch.Restart();
                    var sent = await PublishEventAsync();
                    watch.Stop();
                    var afterCount = _eventBuffer.Count;
                    if (sent > 0)
                    {
                        successCounter++;
                        LogEventsPublished(sent, watch.ElapsedMilliseconds, afterCount);
                    }
                }
                catch (Exception e)
                {
                    failureCounter++;
                    LogPublishEventFailed(e, _eventBuffer.Count, failureCounter);
                }

                if (downgraded == false && failureCounter >= _options.FailureCountBeforeDowngrade)
                {
                    LogIntegrationEventPublisherDowngraded();
                    downgraded = true;
                    UseTimer(downgradedInterval);
                    successCounter = 0;
                }

                // Empty cycles do not count, only cycles that published events prove the provider is reachable again.
                if (downgraded && successCounter >= _options.SuccessCountBeforeRecover)
                {
                    downgraded = false;
                    UseTimer(normalInterval);
                    failureCounter = 0;
                    LogIntegrationEventPublisherRecoveredFromDowngrade();
                }
            }
        }
        finally
        {
            currentTimer.Dispose();
        }

        void UseTimer(TimeSpan interval)
        {
            currentTimer.Dispose();
            currentTimer = new PeriodicTimer(interval);
        }
    }

    private async Task<int> PublishEventAsync()
    {
        if (_eventBuffer.Count == 0)
        {
            return 0;
        }

        using var scope = _serviceProvider.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<IEventBusProvider>();
        var publishedEventCount = 0;
        while (_eventBuffer.Count > 0 && publishedEventCount != _options.MaximumBatchSize)
        {
            var buffered = _eventBuffer.Peek();
            if (buffered is null)
            {
                break;
            }

            await provider.PublishAsync(buffered.Name, buffered.Event);
            _eventBuffer.Pop();
            publishedEventCount++;
        }

        return publishedEventCount;
    }

    [LoggerMessage(LogLevel.Information, "Integration event publisher running")]
    partial void LogIntegrationEventPublisherStarted();

    [LoggerMessage(LogLevel.Information, "Published {PublishedEventCount} events in {Duration} ms, resting count: {RestingEventCount}")]
    partial void LogEventsPublished(int publishedEventCount, long duration, int restingEventCount);

    [LoggerMessage(LogLevel.Warning, "Publish integration event failed, pending count: {Count}, failure count: {FailureCount}")]
    partial void LogPublishEventFailed(Exception e, int count, int failureCount);

    [LoggerMessage(LogLevel.Error, "Integration event publisher downgraded")]
    partial void LogIntegrationEventPublisherDowngraded();

    [LoggerMessage(LogLevel.Warning, "Integration event publisher recovered from downgrade")]
    partial void LogIntegrationEventPublisherRecoveredFromDowngrade();
}
