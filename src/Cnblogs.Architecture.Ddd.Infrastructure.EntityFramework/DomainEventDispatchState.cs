using System.Runtime.CompilerServices;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Cnblogs.Architecture.Ddd.Infrastructure.EntityFramework;

/// <summary>
///     一个 <see cref="DbContext" /> 上的领域事件派发状态。同一作用域内共享该上下文的所有仓储共用这份状态，
///     因此任一仓储在派发领域事件时，其他仓储的保存也知道当前处于派发过程中。
/// </summary>
internal sealed class DomainEventDispatchState
{
    private static readonly ConditionalWeakTable<DbContext, DomainEventDispatchState> States = new();

    /// <summary>
    ///     是否有领域事件处理器正在执行。此时再次保存只写入更改，领域事件留给外层循环统一派发。
    /// </summary>
    public bool IsDispatching { get; set; }

    /// <summary>
    ///     处理器执行期间保存的事件，等待外层循环派发。
    /// </summary>
    public List<IDomainEvent> PendingDomainEvents { get; } = [];

    /// <summary>
    ///     获取 <paramref name="context" /> 对应的派发状态。
    /// </summary>
    /// <param name="context"><see cref="DbContext" />。</param>
    /// <returns>派发状态。</returns>
    public static DomainEventDispatchState Get(DbContext context)
    {
        return States.GetValue(context, _ => new DomainEventDispatchState());
    }
}
