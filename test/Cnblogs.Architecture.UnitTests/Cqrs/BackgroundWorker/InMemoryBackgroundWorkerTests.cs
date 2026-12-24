using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

public class InMemoryBackgroundWorkerTests
{
    [Fact]
    public async Task EnqueueAsync_SameKeyWaiting_NotEnqueuedAsync()
    {
        // Arrange
        var worker = CreateWorker();

        // Act
        var first = await worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        var second = await worker.EnqueueAsync(new FakeBackgroundCommand(2), "key");

        // Assert — the caller still gets the key of the request that is already waiting
        Assert.Equal(new BackgroundJobEnqueueResult("key", true), first);
        Assert.Equal(new BackgroundJobEnqueueResult("key", false), second);
        Assert.Equal(1, await DequeueIdAsync(worker));
        Assert.False(worker.Reader.TryRead(out _));
    }

    [Fact]
    public async Task EnqueueAsync_DifferentKeys_BothEnqueuedAsync()
    {
        // Arrange
        var worker = CreateWorker();

        // Act
        var first = await worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        var second = await worker.EnqueueAsync(new FakeBackgroundCommand(2), "other-key");

        // Assert
        Assert.True(first.Enqueued);
        Assert.True(second.Enqueued);
        Assert.Equal(1, await DequeueIdAsync(worker));
        Assert.Equal(2, await DequeueIdAsync(worker));
    }

    [Fact]
    public async Task EnqueueAsync_KeyNotProvided_GeneratesUniqueKeyAsync()
    {
        // Arrange
        var worker = CreateWorker();

        // Act
        var first = await worker.EnqueueAsync(new FakeBackgroundCommand(1));
        var second = await worker.EnqueueAsync(new FakeBackgroundCommand(1));

        // Assert
        Assert.True(Guid.TryParse(first.DeduplicationKey, out _));
        Assert.True(Guid.TryParse(second.DeduplicationKey, out _));
        Assert.NotEqual(first.DeduplicationKey, second.DeduplicationKey);
        Assert.Equal(2, worker.PendingCount);
    }

    [Fact]
    public async Task EnqueueAsync_SameKeyOtherRequestTypeWaiting_NotEnqueuedAsync()
    {
        // Arrange — a key identifies the work in the whole queue, it is not scoped to a request type
        var worker = CreateWorker();

        // Act
        var first = await worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        var second = await worker.EnqueueAsync(new FakeVoidBackgroundRequest(1), "key");

        // Assert
        Assert.True(first.Enqueued);
        Assert.False(second.Enqueued);
        Assert.Equal(1, worker.PendingCount);
    }

    [Fact]
    public async Task EnqueueAsync_StartedJobDoesNotHoldKeyAsync()
    {
        // Arrange
        var worker = CreateWorker();
        await worker.EnqueueAsync(new FakeBackgroundCommand(1), "key");
        var first = await worker.Reader.ReadAsync();

        // Act — the key is released on dequeue, not when the request finished
        worker.Start(first);
        var queued = await worker.EnqueueAsync(new FakeBackgroundCommand(2), "key");

        // Assert
        Assert.True(queued.Enqueued);
    }

    [Fact]
    public async Task EnqueueAsync_QueueFull_WaitsUntilDequeuedAsync()
    {
        // Arrange
        var worker = CreateWorker(1);
        await worker.EnqueueAsync(new FakeBackgroundCommand(1));

        // Act
        var second = worker.EnqueueAsync(new FakeBackgroundCommand(2));
        var completedBeforeDequeue = second.IsCompleted;
        var dequeuedId = await DequeueIdAsync(worker);
        var queued = await second;

        // Assert
        Assert.False(completedBeforeDequeue);
        Assert.Equal(1, dequeuedId);
        Assert.True(queued.Enqueued);
        Assert.Equal(2, await DequeueIdAsync(worker));
    }

    [Fact]
    public async Task EnqueueAsync_QueueFullAndCancelled_ReleasesKeyAsync()
    {
        // Arrange
        var worker = CreateWorker(1);
        await worker.EnqueueAsync(new FakeBackgroundCommand(1));
        using var cts = new CancellationTokenSource();

        // Act
        var waiting = worker.EnqueueAsync(new FakeBackgroundCommand(2), "key", cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await DequeueIdAsync(worker);
        var queued = await worker.EnqueueAsync(new FakeBackgroundCommand(3), "key");

        // Assert
        Assert.True(queued.Enqueued);
    }

    [Fact]
    public async Task GetJob_Waiting_ReturnsRequestAndEnqueuedTimeAsync()
    {
        // Arrange
        var clock = new TestTimeProvider();
        var worker = CreateWorker(clock: clock);
        var request = new FakeBackgroundCommand(1);
        await worker.EnqueueAsync(request, "key");

        // Act
        var job = worker.GetJob("key");

        // Assert
        Assert.NotNull(job);
        Assert.Equal(BackgroundJobStatus.Waiting, job.Status);
        Assert.Same(request, job.Request);
        Assert.Equal(clock.GetUtcNow(), job.EnqueuedAt);
        Assert.Null(job.StartedAt);
    }

    [Fact]
    public void GetJob_UnknownKey_ReturnsNull()
    {
        // Arrange
        var worker = CreateWorker();

        // Act & Assert
        Assert.Null(worker.GetJob("unknown"));
    }

    [Fact]
    public void Constructor_CapacityNotPositive_Throws()
    {
        // Arrange
        var options = Options.Create(new BackgroundWorkerOptions { Capacity = 0 });

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryBackgroundWorker(options));
    }

    [Fact]
    public void Constructor_NegativeRetention_Throws()
    {
        // Arrange
        var options = Options.Create(new BackgroundWorkerOptions { Retention = TimeSpan.FromSeconds(-1) });

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryBackgroundWorker(options));
    }

    private static InMemoryBackgroundWorker CreateWorker(int capacity = 100, TestTimeProvider? clock = null)
    {
        return new InMemoryBackgroundWorker(Options.Create(new BackgroundWorkerOptions { Capacity = capacity }), clock);
    }

    private static async Task<int> DequeueIdAsync(InMemoryBackgroundWorker worker)
    {
        var job = await worker.Reader.ReadAsync();
        return ((FakeBackgroundCommand)job.Request).Id;
    }
}
