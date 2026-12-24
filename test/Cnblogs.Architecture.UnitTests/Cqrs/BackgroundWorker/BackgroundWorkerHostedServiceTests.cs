using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

public class BackgroundWorkerHostedServiceTests
{
    [Fact]
    public async Task ExecuteAsync_RequestEnqueued_HandlerRunsAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();

        // Act
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));

        // Assert
        await host.WaitUntilExecutedAsync(1);
        Assert.Equal(1, Assert.Single(host.Log.Executed).Id);
    }

    [Fact]
    public async Task ExecuteAsync_RequestWithoutResponse_HandlerRunsAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();

        // Act
        await host.Worker.EnqueueAsync(new FakeVoidBackgroundRequest(1));

        // Assert
        await host.WaitUntilExecutedAsync(1);
        Assert.Equal(1, Assert.Single(host.Log.Executed).Id);
    }

    [Fact]
    public async Task EnqueueAsync_KeyNotProvided_GeneratedKeyTracksJobAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();

        // Act
        var queued = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));
        await host.WaitUntilStatusAsync(queued.DeduplicationKey, BackgroundJobStatus.Succeeded);

        // Assert
        Assert.True(Guid.TryParse(queued.DeduplicationKey, out _));
        Assert.Equal(new FakeBackgroundCommand(1), host.Worker.GetJob(queued.DeduplicationKey)!.Request);
    }

    [Fact]
    public async Task ExecuteAsync_TwoRequests_EachRunsInNewScopeAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();

        // Act
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2));

        // Assert
        await host.WaitUntilExecutedAsync(2);
        Assert.NotEqual(host.Log.Executed[0].ScopeId, host.Log.Executed[1].ScopeId);
    }

    [Fact]
    public async Task ExecuteAsync_FirstRequestStillRunning_SecondRequestWaitsAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2));
        await host.WaitUntilExecutedAsync(1);

        // Act
        await Task.Delay(100);

        // Assert — the second request only starts after the first one returned
        Assert.DoesNotContain(host.Log.Executed, x => x.Id == 2);
        host.Log.Blocker.SetResult();
        await host.WaitUntilExecutedAsync(2);
        Assert.Equal(new[] { 1, 2 }, host.Log.Executed.Select(x => x.Id).ToArray());
    }

    [Fact]
    public async Task EnqueueAsync_SameKeyWaiting_SecondNotEnqueuedAsync()
    {
        // Arrange — the first request keeps the worker busy, so the second one has to wait in the queue
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));
        await host.WaitUntilExecutedAsync(1);

        // Act
        var first = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2), "key");
        var second = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(3), "key");

        // Assert
        Assert.True(first.Enqueued);
        Assert.False(second.Enqueued);
        host.Log.Blocker.SetResult();
        await host.WaitUntilExecutedAsync(2);
        Assert.Equal(new[] { 1, 2 }, host.Log.Executed.Select(x => x.Id).ToArray());
    }

    [Fact]
    public async Task EnqueueAsync_SameKeyEnqueuedWhileRunning_IsQueuedBehindAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        await host.WaitUntilExecutedAsync(1);

        // Act — the key was released on dequeue, so the same key can be queued again while the first request runs
        var queued = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2), "key");

        // Assert
        Assert.True(queued.Enqueued);
        host.Log.Blocker.SetResult();
        await host.WaitUntilExecutedAsync(2);
        Assert.Equal(new[] { 1, 2 }, host.Log.Executed.Select(x => x.Id).ToArray());
    }

    [Fact]
    public async Task GetJob_Running_ReportsRunningAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        await host.WaitUntilStatusAsync("key", BackgroundJobStatus.Running);

        // Act
        var job = host.Worker.GetJob("key");

        // Assert
        Assert.Equal(BackgroundJobStatus.Running, job?.Status);
        Assert.NotNull(job?.StartedAt);
        Assert.Null(job.FinishedAt);
        host.Log.Blocker.SetResult();
        await host.WaitUntilStatusAsync("key", BackgroundJobStatus.Succeeded);
    }

    [Fact]
    public async Task GetJob_Failed_ReportsFailureReasonAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();

        // Act
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1, Fail: true), "failed-response");
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2, Throw: true), "thrown");

        // Assert
        await host.WaitUntilStatusAsync("failed-response", BackgroundJobStatus.Failed);
        await host.WaitUntilStatusAsync("thrown", BackgroundJobStatus.Failed);
        Assert.Equal(BackgroundTestError.Default.Name, host.Worker.GetJob("failed-response")?.ErrorMessage);
        Assert.Equal("The request failed.", host.Worker.GetJob("thrown")?.ErrorMessage);
    }

    [Fact]
    public async Task GetJob_Succeeded_KeptUntilRetentionElapsedAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        await host.WaitUntilStatusAsync("key", BackgroundJobStatus.Succeeded);

        // Act
        host.Clock.Advance(TestHost.Retention - TimeSpan.FromSeconds(1));
        var kept = host.Worker.GetJob("key");
        host.Clock.Advance(TimeSpan.FromSeconds(2));

        // Assert
        Assert.Equal(BackgroundJobStatus.Succeeded, kept?.Status);
        Assert.Null(host.Worker.GetJob("key"));
    }

    [Fact]
    public async Task GetJob_SameKeyEnqueuedAgain_ReturnsLatestJobAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        await host.WaitUntilStatusAsync("key", BackgroundJobStatus.Succeeded);

        // Act
        var again = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2), "key");
        await host.WaitUntilExecutedAsync(2);

        // Assert
        Assert.True(again.Enqueued);
        Assert.Equal(new FakeBackgroundCommand(2), host.Worker.GetJob("key")?.Request);
    }

    [Fact]
    public async Task TryCancel_WaitingJob_NotExecutedAsync()
    {
        // Arrange — the first request keeps the worker busy, the second one waits in the queue
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));
        await host.WaitUntilExecutedAsync(1);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2), "key");
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(3));

        // Act
        var cancelled = host.Worker.TryCancel("key");
        host.Log.Blocker.SetResult();

        // Assert — the cancelled request is skipped when it leaves the queue, the one behind it still runs
        Assert.True(cancelled);
        await host.WaitUntilExecutedAsync(2);
        Assert.Equal(new[] { 1, 3 }, host.Log.Executed.Select(x => x.Id).ToArray());
        Assert.Equal(BackgroundJobStatus.Cancelled, host.Worker.GetJob("key")?.Status);
    }

    [Fact]
    public async Task TryCancel_WaitingJobThenEnqueueSameKey_NewJobExecutedAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));
        await host.WaitUntilExecutedAsync(1);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2), "key");
        host.Worker.TryCancel("key");

        // Act — the cancelled request no longer holds the key
        var requeued = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(3), "key");
        host.Log.Blocker.SetResult();

        // Assert
        Assert.True(requeued.Enqueued);
        await host.WaitUntilExecutedAsync(2);
        Assert.Equal(new[] { 1, 3 }, host.Log.Executed.Select(x => x.Id).ToArray());
        Assert.Equal(BackgroundJobStatus.Succeeded, host.Worker.GetJob("key")?.Status);
    }

    [Fact]
    public async Task TryCancel_RunningJob_HandlerIsCancelledAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        await host.WaitUntilStatusAsync("key", BackgroundJobStatus.Running);

        // Act
        var cancelled = host.Worker.TryCancel("key");

        // Assert — the handler honours the cancellation token it was given, a cancellation is not an error
        Assert.True(cancelled);
        await host.WaitUntilStatusAsync("key", BackgroundJobStatus.Cancelled);
        Assert.False(host.Worker.TryCancel("key"));
        host.Logger.DidNotReceive()
            .Log(
                LogLevel.Error,
                Arg.Any<EventId>(),
                Arg.Any<object>(),
                Arg.Any<Exception>(),
                Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task TryCancel_UnknownOrFinishedJob_ReturnsFalse()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        var queued = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        await host.WaitUntilStatusAsync("key", BackgroundJobStatus.Succeeded);

        // Act & Assert
        Assert.False(host.Worker.TryCancel("unknown"));
        Assert.False(host.Worker.TryCancel(queued.DeduplicationKey));
    }

    [Fact]
    public async Task ExecuteAsync_HandlerThrows_LogsErrorAndContinuesAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();

        // Act
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1, Throw: true));
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2));

        // Assert
        await host.WaitUntilExecutedAsync(2);
        host.Logger.Received(1).Log(
            LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Is<Exception>(e => e is InvalidOperationException),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task ExecuteAsync_ResponseFailed_LogsWarningAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();

        // Act
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1, Fail: true));

        // Assert
        await host.WaitUntilExecutedAsync(1);
        host.Logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            null,
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task StopAsync_RequestRunningAndAnotherWaiting_StopsWithoutThrowAsync()
    {
        // Arrange
        await using var host = await TestHost.StartAsync();
        host.Log.Blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = await host.Worker.EnqueueAsync(new FakeBackgroundCommand(1));
        await host.WaitUntilExecutedAsync(1);
        await host.Worker.EnqueueAsync(new FakeBackgroundCommand(2));

        // Act
        var stop = host.Service.StopAsync(CancellationToken.None);
        var stopped = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(10))) == stop;

        // Assert — the running request is cancelled, the waiting one stays in the queue and is reported
        Assert.True(stopped, "StopAsync did not return.");
        Assert.Single(host.Log.Executed);
        Assert.Equal(BackgroundJobStatus.Cancelled, host.Worker.GetJob(running.DeduplicationKey)?.Status);
        host.Logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            null,
            Arg.Any<Func<object, Exception?, string>>());
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (condition() == false)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition was not met within 10 seconds.");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>
    ///     A service provider with the background worker and its test handlers, plus a running
    ///     <see cref="BackgroundWorkerHostedService" /> whose logs go to a substitute logger and whose clock the test
    ///     advances.
    /// </summary>
    private sealed class TestHost : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly BackgroundWorkerHostedService _service;

        private TestHost(
            ServiceProvider provider,
            BackgroundWorkerHostedService service,
            // ReSharper disable once ContextualLoggerProblem
            ILogger<BackgroundWorkerHostedService> logger,
            TestTimeProvider clock)
        {
            _provider = provider;
            _service = service;
            Logger = logger;
            Clock = clock;
            Worker = provider.GetRequiredService<IBackgroundWorker>();
            Log = provider.GetRequiredService<BackgroundExecutionLog>();
        }

        /// <summary>
        ///     How long finished jobs stay queryable in this host.
        /// </summary>
        public static readonly TimeSpan Retention = TimeSpan.FromMinutes(5);

        public IBackgroundWorker Worker { get; }

        public BackgroundExecutionLog Log { get; }

        public ILogger<BackgroundWorkerHostedService> Logger { get; }

        public TestTimeProvider Clock { get; }

        public BackgroundWorkerHostedService Service => _service;

        public static async Task<TestHost> StartAsync()
        {
            var services = new ServiceCollection();
            var clock = new TestTimeProvider();
            services.AddLogging();
            services.AddSingleton<BackgroundExecutionLog>();
            services.AddScoped<BackgroundScopeProbe>();
            // Registered like an application would register its own TimeProvider, the worker picks it up.
            services.AddSingleton<TimeProvider>(clock);
            services.AddCqrs(typeof(FakeBackgroundCommandHandler).Assembly)
                .AddBackgroundWorker(o => o.Retention = Retention);
            var provider = services.BuildServiceProvider();
            var logger = Substitute.For<ILogger<BackgroundWorkerHostedService>>();
            var service = new BackgroundWorkerHostedService(
                provider,
                provider.GetRequiredService<InMemoryBackgroundWorker>(),
                new TestLogger(logger));
            await service.StartAsync(CancellationToken.None);
            return new TestHost(provider, service, logger, clock);
        }

        /// <summary>
        ///     Waits until at least <paramref name="count" /> requests started executing.
        /// </summary>
        public async Task WaitUntilExecutedAsync(int count)
        {
            await WaitUntilAsync(() => Log.Executed.Length >= count);
        }

        /// <summary>
        ///     Waits until the job with the given key reached a status.
        /// </summary>
        public async Task WaitUntilStatusAsync(string deduplicationKey, BackgroundJobStatus status)
        {
            await WaitUntilAsync(() => Worker.GetJob(deduplicationKey)?.Status == status);
        }

        public async ValueTask DisposeAsync()
        {
            // Release a blocked handler, StopAsync would otherwise wait for it until the test times out.
            Log.Blocker?.TrySetResult();
            await _service.StopAsync(CancellationToken.None);
            await _provider.DisposeAsync();
        }
    }

    // Source-generated log calls reach the generic ILogger.Log&lt;TState&gt;, which the substitute can not match with
    // non-generic arguments, so every call is forwarded to the non-generic overload.
    // ReSharper disable once ContextualLoggerProblem
    private class TestLogger(ILogger<BackgroundWorkerHostedService> logger) : ILogger<BackgroundWorkerHostedService>
    {
        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return logger.BeginScope(state);
        }

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            logger.Log<object>(logLevel, eventId, state!, exception, (_, _) => string.Empty);
        }
    }
}
