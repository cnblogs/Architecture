namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     后台队列的选项。
/// </summary>
public class BackgroundWorkerOptions
{
    /// <summary>
    ///     队列中最多可以等待的请求数。队列已满时，新的入队会等待到有空位为止。默认 1000。
    /// </summary>
    public int Capacity { get; set; } = 1000;

    /// <summary>
    ///     任务结束后保留多久供 <c>GetJob</c> 查询，过期后清理。默认 5 分钟；设为 <see cref="TimeSpan.Zero"/> 则结束后不保留。
    /// </summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromMinutes(5);
}
