namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     后台任务的状态。
/// </summary>
public enum BackgroundJobStatus
{
    /// <summary>
    ///     在队列中等待执行。
    /// </summary>
    Waiting,

    /// <summary>
    ///     正在执行。
    /// </summary>
    Running,

    /// <summary>
    ///     执行成功。
    /// </summary>
    Succeeded,

    /// <summary>
    ///     执行失败：响应是失败的 <see cref="CommandResponse"/>，或者处理器抛出了异常。
    /// </summary>
    Failed,

    /// <summary>
    ///     被取消：执行前被取消而没有执行，或者执行中收到取消信号后以 <see cref="OperationCanceledException"/> 结束。
    /// </summary>
    Cancelled
}
