namespace Cnblogs.Architecture.Ddd.Domain.Abstractions;

/// <summary>
///     定义 UnitOfWork 的提交边界。同一个数据库上下文作用域内暂存的更改都在这里一起提交，
///     不受 <see cref="IUnitOfWork{TEntity,TKey}" /> 的实体类型限制，因此可以把多个聚合放在同一个事务里保存。
///     通常通过 <see cref="IRepository{TEntity,TKey}.UnitOfWork" /> 获取。
/// </summary>
/// <example>
///     <para>下面的两个聚合由不同的仓储暂存，但会在同一个事务中提交：</para>
///     <code>
///     orderRepository.UnitOfWork.Add(order);
///     inventoryRepository.UnitOfWork.Update(inventory);
///     await orderRepository.UnitOfWork.SaveEntitiesAsync();
///     </code>
/// </example>
public interface IUnitOfWork
{
    /// <summary>
    ///     <para>丢弃本作用域内所有尚未保存的更改：新增的实体不再被跟踪，被修改和待删除的实体恢复为修改前的状态，实体上的领域事件一并清除。</para>
    ///     <para>不会回滚已经提交的数据，也不会回滚调用方自行开启的事务。
    ///     基于变更跟踪的实现（例如 EF Core）会恢复实体状态；整体替换的实现（例如 MongoDb）只清除暂存的写入，内存中的实体对象保持不变。</para>
    /// </summary>
    void DiscardChanges();

    /// <summary>
    ///     <para>提交所有更改，但不派发领域事件，实体上的领域事件会原样保留。</para>
    ///     <para>调用方已经开启的事务会被加入，而不会在这里提交。</para>
    /// </summary>
    /// <param name="cancellationToken"><see cref="CancellationToken" />。</param>
    /// <returns>更改的行数。</returns>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     <para>提交所有更改并派发领域事件。</para>
    ///     <para>
    ///         领域事件处理器与本次更改处于同一个事务中：先保存以分配主键，再派发事件；处理器里暂存的更改、
    ///         以及处理器里再次调用仓储的即时方法产生的更改，都会由下一轮保存带入同一个事务，处理器新产生的领域事件也会继续派发，
    ///         直到没有新的事件为止，最后统一提交。处理器抛出异常时全部回滚。
    ///     </para>
    ///     <para>因此处理器在提交前执行，依赖“已提交数据”的副作用（例如入队后台任务）不要放在这里，应改由仓储的即时方法触发。</para>
    ///     <para>失败时事务回滚，本次更改在内存中的暂存也会被丢弃（效果同 <see cref="DiscardChanges" />，已经写入过事务的实体会被解除跟踪），重试需要重新执行业务逻辑。</para>
    ///     <para>调用方已经开启的事务会被加入，而不会在这里提交。</para>
    /// </summary>
    /// <param name="cancellationToken"><see cref="CancellationToken" />。</param>
    /// <returns>更改的行数，包含处理器带来的更改。</returns>
    /// <exception cref="InvalidOperationException">领域事件派发的轮数达到上限后仍有新的事件，通常是处理器之间互相触发事件形成了循环。</exception>
    Task<int> SaveEntitiesAsync(CancellationToken cancellationToken = default);
}
