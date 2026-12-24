using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     一个后台任务的信息，由 <see cref="IBackgroundWorker.GetJob"/> 返回。
/// </summary>
/// <param name="DeduplicationKey">去重键。</param>
/// <param name="Status">状态。</param>
/// <param name="Request">
///     排队执行的请求，总是一个 <see cref="IBaseRequest"/>。声明为 <see cref="object"/> 是为了序列化时输出它实际的类型和内容。
/// </param>
/// <param name="EnqueuedAt">入队时间（UTC）。</param>
/// <param name="StartedAt">开始执行的时间（UTC），还没有开始时为 <c>null</c>。</param>
/// <param name="FinishedAt">结束的时间（UTC），还没有结束时为 <c>null</c>。</param>
/// <param name="ErrorMessage">失败的原因，没有失败时为 <c>null</c>。</param>
public sealed record BackgroundJobInfo(
    string DeduplicationKey,
    BackgroundJobStatus Status,
    object Request,
    DateTimeOffset EnqueuedAt,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? FinishedAt = null,
    string? ErrorMessage = null);
