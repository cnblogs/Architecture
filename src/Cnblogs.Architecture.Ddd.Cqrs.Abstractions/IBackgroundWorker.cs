using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     后台队列。把请求排入队列，由宿主中的后台服务依次执行；调用方不需要等待结果，但可以按去重键查询任务的状态或者取消它。
/// </summary>
/// <remarks>
///     <para>同一时刻只执行一个请求，执行顺序与入队顺序一致。每个请求都在新的依赖注入作用域中通过 <c>IMediator.Send</c> 执行，
///     校验、日志等管道行为照常生效。</para>
///     <para>排队的请求应当能承受重复执行和丢失：进程重启时队列里尚未执行的请求不会恢复；多实例部署时各实例的队列互相独立，
///     去重、状态查询和取消都只在当前实例内生效。</para>
/// </remarks>
public interface IBackgroundWorker
{
    /// <summary>
    ///     把请求排入后台队列。
    /// </summary>
    /// <param name="request">
    ///     要排队执行的请求，通常是命令。请求的响应会被丢弃，只有失败的 <see cref="CommandResponse"/> 会被记录为警告日志。
    /// </param>
    /// <param name="deduplicationKey">
    ///     去重键，也是这个任务在查询状态和取消时的标识。队列中已有带着相同键的任务在等待时，本次不会入队。
    ///     键需要在队列内唯一，建议带上业务前缀（例如 <c>catalog-category-cleanup:1-2</c>）；不传时自动生成一个 GUID 作为键并随结果返回。
    /// </param>
    /// <param name="cancellationToken">队列已满时，入队会等待到有空位为止；此令牌用于取消等待。</param>
    /// <returns>本次请求的去重键，以及它是否已入队。</returns>
    /// <exception cref="OperationCanceledException">队列已满，且 <paramref name="cancellationToken"/> 在等待空位时被取消。</exception>
    /// <example>
    ///     在领域事件处理器中把“清理变空的品类”排入后台。批量删除时每个产品都会发布一个事件，但同一个品类只会排入一次：
    ///     <code>
    ///     public class CatalogCategoryCleanupHandler(IBackgroundWorker backgroundWorker)
    ///         : IDomainEventHandler&lt;CatalogProductDeletedDomainEvent&gt;
    ///     {
    ///         public Task Handle(CatalogProductDeletedDomainEvent notification, CancellationToken cancellationToken)
    ///         {
    ///             return backgroundWorker.EnqueueAsync(
    ///                 new CleanupCatalogCategoriesCommand(notification.CatalogId, notification.CategoryId),
    ///                 $"catalog-category-cleanup:{notification.CatalogId}-{notification.CategoryId}",
    ///                 cancellationToken);
    ///         }
    ///     }
    ///     </code>
    /// </example>
    Task<BackgroundJobEnqueueResult> EnqueueAsync(
        IBaseRequest request,
        string? deduplicationKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     查询一个去重键对应的任务。同一个键入队过多次时，返回最近一次入队的任务。
    /// </summary>
    /// <param name="deduplicationKey">去重键。</param>
    /// <returns>任务的信息；没有这个键的任务，或者任务结束已经超过保留期时为 <c>null</c>。</returns>
    /// <example>
    ///     <code>
    ///     var queued = await backgroundWorker.EnqueueAsync(new RebuildSearchIndexCommand(categoryId));
    ///     // ...稍后
    ///     if (backgroundWorker.GetJob(queued.DeduplicationKey) is { Status: BackgroundJobStatus.Failed } job)
    ///     {
    ///         logger.LogWarning("重建搜索索引失败：{Message}", job.ErrorMessage);
    ///     }
    ///     </code>
    /// </example>
    BackgroundJobInfo? GetJob(string deduplicationKey);

    /// <summary>
    ///     尽可能取消一个去重键对应的任务：还在等待的任务不会再执行；正在执行的任务会收到取消信号，
    ///     是否停下来取决于处理器是否响应 <c>CancellationToken</c>。
    /// </summary>
    /// <param name="deduplicationKey">去重键。</param>
    /// <returns>有任务可以取消时为 <c>true</c>；没有这个键的任务，或者任务已经结束时为 <c>false</c>。</returns>
    /// <example>
    ///     <code>
    ///     // 只在任务还没有开始时取消
    ///     if (backgroundWorker.GetJob(key) is { Status: BackgroundJobStatus.Waiting })
    ///     {
    ///         backgroundWorker.TryCancel(key);
    ///     }
    ///     </code>
    /// </example>
    bool TryCancel(string deduplicationKey);
}
