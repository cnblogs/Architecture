using System.Threading.Channels;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using MediatR;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     <see cref="IBackgroundWorker"/> 的默认实现：进程内的有界队列，由 <see cref="BackgroundWorkerHostedService"/> 消费。
/// </summary>
/// <remarks>
///     <para>去重键在请求出队时就被释放，而不是等执行结束。因此一个请求执行期间入队的同键请求会排在后面再执行一次，
///     执行期间发生的变更不会被漏掉。</para>
///     <para>每个任务的状态保留到结束后的 <see cref="BackgroundWorkerOptions.Retention"/>，之后被清理；同一个键再次入队时，
///     之前的记录会被新的任务取代。</para>
/// </remarks>
public sealed class InMemoryBackgroundWorker : IBackgroundWorker
{
    private readonly object _gate = new();
    private readonly Dictionary<string, BackgroundJob> _jobs = new();
    private readonly Queue<BackgroundJob> _finished = new();
    private readonly BackgroundWorkerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Channel<BackgroundJob> _channel;

    /// <summary>
    ///     创建一个 <see cref="InMemoryBackgroundWorker"/>。
    /// </summary>
    /// <param name="options">后台队列的选项。</param>
    /// <param name="timeProvider">时间提供器，用于记录任务的时间并判断是否过了保留期。默认使用系统时间。</param>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <see cref="BackgroundWorkerOptions.Capacity"/> 小于等于 0，或者 <see cref="BackgroundWorkerOptions.Retention"/> 小于 0。
    /// </exception>
    public InMemoryBackgroundWorker(IOptions<BackgroundWorkerOptions> options, TimeProvider? timeProvider = null)
    {
        _options = options.Value;
        if (_options.Capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BackgroundWorkerOptions.Capacity),
                _options.Capacity,
                "The queue capacity must be greater than zero.");
        }

        if (_options.Retention < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BackgroundWorkerOptions.Retention),
                _options.Retention,
                "The retention must be greater than or equal to zero.");
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
        _channel = Channel.CreateBounded<BackgroundJob>(new BoundedChannelOptions(_options.Capacity)
        {
            // 队列满时 WriteAsync 等待空位，而不是丢弃请求或抛出异常
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    /// <summary>
    ///     队列中等待执行的请求数。
    /// </summary>
    internal int PendingCount => _channel.Reader.Count;

    /// <summary>
    ///     队列的读取端，供 <see cref="BackgroundWorkerHostedService"/> 使用。
    /// </summary>
    internal ChannelReader<BackgroundJob> Reader => _channel.Reader;

    /// <inheritdoc />
    public async Task<BackgroundJobEnqueueResult> EnqueueAsync(
        IBaseRequest request,
        string? deduplicationKey = null,
        CancellationToken cancellationToken = default)
    {
        deduplicationKey ??= Guid.NewGuid().ToString();
        BackgroundJob job;
        lock (_gate)
        {
            // 只有等待中的任务占着去重键：正在执行或者已经结束的任务，同一个键可以再次入队
            if (_jobs.TryGetValue(deduplicationKey, out var waiting) && waiting.Status == BackgroundJobStatus.Waiting)
            {
                return new BackgroundJobEnqueueResult(deduplicationKey, false);
            }

            job = new BackgroundJob(request, deduplicationKey, _timeProvider.GetUtcNow());
            _jobs[deduplicationKey] = job;
            EvictExpired();
        }

        try
        {
            await _channel.Writer.WriteAsync(job, cancellationToken);
        }
        catch
        {
            // 请求没有进入队列，把去重键让出来
            lock (_gate)
            {
                if (_jobs.TryGetValue(deduplicationKey, out var current) && current == job)
                {
                    _jobs.Remove(deduplicationKey);
                }
            }

            throw;
        }

        return new BackgroundJobEnqueueResult(deduplicationKey, true);
    }

    /// <inheritdoc />
    public BackgroundJobInfo? GetJob(string deduplicationKey)
    {
        lock (_gate)
        {
            EvictExpired();
            return _jobs.TryGetValue(deduplicationKey, out var job) && IsExpired(job) == false
                ? job.ToInfo()
                : null;
        }
    }

    /// <inheritdoc />
    public bool TryCancel(string deduplicationKey)
    {
        lock (_gate)
        {
            EvictExpired();
            if (_jobs.TryGetValue(deduplicationKey, out var job) == false || IsExpired(job))
            {
                return false;
            }

            if (job.Status == BackgroundJobStatus.Waiting)
            {
                Finish(job, BackgroundJobStatus.Cancelled, null);
                return true;
            }

            if (job.Status == BackgroundJobStatus.Running)
            {
                // 持有锁时取消：任务结束时取消源会被释放，离开锁再取消可能遇到已释放的对象
                job.Cancellation!.Cancel();
                return true;
            }

            return false;
        }
    }

    /// <summary>
    ///     任务出队，标记为正在执行。
    /// </summary>
    /// <param name="job">出队的任务。</param>
    /// <returns>执行期间使用的取消源；任务在等待期间被取消时返回 <c>null</c>，调用方直接跳过它。</returns>
    internal CancellationTokenSource? Start(BackgroundJob job)
    {
        lock (_gate)
        {
            if (job.Status != BackgroundJobStatus.Waiting)
            {
                return null;
            }

            job.Status = BackgroundJobStatus.Running;
            job.StartedAt = _timeProvider.GetUtcNow();
            job.Cancellation = new CancellationTokenSource();
            return job.Cancellation;
        }
    }

    /// <summary>
    ///     任务结束，记录结果。
    /// </summary>
    /// <param name="job">结束的任务。</param>
    /// <param name="status">结束时的状态。</param>
    /// <param name="errorMessage">失败的原因。</param>
    internal void Complete(BackgroundJob job, BackgroundJobStatus status, string? errorMessage)
    {
        lock (_gate)
        {
            job.Cancellation?.Dispose();
            job.Cancellation = null;
            Finish(job, status, errorMessage);
            EvictExpired();
        }
    }

    private void Finish(BackgroundJob job, BackgroundJobStatus status, string? errorMessage)
    {
        var now = _timeProvider.GetUtcNow();
        job.Status = status;
        job.ErrorMessage = errorMessage;
        job.FinishedAt = now;
        job.ExpiresAt = now + _options.Retention;
        _finished.Enqueue(job);
    }

    private bool IsExpired(BackgroundJob job)
    {
        return job.ExpiresAt is { } expires && expires <= _timeProvider.GetUtcNow();
    }

    private void EvictExpired()
    {
        // 任务依次结束，_finished 的头部最先过期；被同键的新任务取代的旧记录不在 _jobs 里，不会误删
        while (_finished.TryPeek(out var oldest) && IsExpired(oldest))
        {
            _finished.Dequeue();
            if (_jobs.TryGetValue(oldest.DeduplicationKey, out var current) && current == oldest)
            {
                _jobs.Remove(oldest.DeduplicationKey);
            }
        }
    }
}
