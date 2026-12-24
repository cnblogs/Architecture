using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     后台队列中的一项：排队的请求和它的状态。状态在请求出队时跟着一起出队，所以不需要另外按键查找。
/// </summary>
/// <remarks>
///     可变的属性都由 <see cref="InMemoryBackgroundWorker"/> 的锁保护。
/// </remarks>
internal sealed class BackgroundJob(IBaseRequest request, string deduplicationKey, DateTimeOffset enqueuedAt)
{
    /// <summary>
    ///     排队执行的请求。
    /// </summary>
    public IBaseRequest Request { get; } = request;

    /// <summary>
    ///     去重键。
    /// </summary>
    public string DeduplicationKey { get; } = deduplicationKey;

    /// <summary>
    ///     入队时间。
    /// </summary>
    public DateTimeOffset EnqueuedAt { get; } = enqueuedAt;

    /// <summary>
    ///     状态。
    /// </summary>
    public BackgroundJobStatus Status { get; set; } = BackgroundJobStatus.Waiting;

    /// <summary>
    ///     开始执行的时间。
    /// </summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>
    ///     结束的时间。
    /// </summary>
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>
    ///     不再被查询、可以清理的时间。
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>
    ///     失败的原因。
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    ///     执行期间的取消源，<see cref="IBackgroundWorker.TryCancel"/> 通过它向正在执行的请求发出取消信号。
    /// </summary>
    public CancellationTokenSource? Cancellation { get; set; }

    /// <summary>
    ///     当前状态的快照。
    /// </summary>
    /// <returns>对外发布的任务信息。</returns>
    public BackgroundJobInfo ToInfo()
    {
        return new BackgroundJobInfo(DeduplicationKey, Status, Request, EnqueuedAt, StartedAt, FinishedAt, ErrorMessage);
    }
}
