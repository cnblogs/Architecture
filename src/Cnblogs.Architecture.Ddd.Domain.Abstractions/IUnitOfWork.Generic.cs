namespace Cnblogs.Architecture.Ddd.Domain.Abstractions;

/// <summary>
///     定义针对单个聚合根的 UnitOfWork，提供暂存更改的方法。提交边界由 <see cref="IUnitOfWork" /> 定义，
///     同一个作用域内的所有 UnitOfWork 共享一个提交边界。
/// </summary>
/// <typeparam name="TEntity">实体类型。</typeparam>
/// <typeparam name="TKey">主键类型。</typeparam>
public interface IUnitOfWork<TEntity, TKey> : IUnitOfWork
    where TEntity : EntityBase, IAggregateRoot
    where TKey : IComparable<TKey>
{
    /// <summary>
    ///     获取实体以供更改。基于变更跟踪的实现（例如 EF Core）中，取出的实体被修改后随保存一起写入，不需要再调用 <see cref="Update(TEntity)" />。
    /// </summary>
    /// <param name="key">主键。</param>
    /// <returns>获取到的实体。</returns>
    Task<TEntity?> GetAsync(TKey key);

    /// <summary>
    ///     暂存一个新增的实体，调用 <see cref="IUnitOfWork.SaveEntitiesAsync" /> 或 <see cref="IUnitOfWork.SaveChangesAsync" /> 后才会写入数据库。
    /// </summary>
    /// <param name="entity">要添加实体。</param>
    /// <returns>被添加的实体。</returns>
    TEntity Add(TEntity entity);

    /// <summary>
    ///     把一个已存在的实体交给 UnitOfWork 跟踪，之后对它的修改会随保存一起写入，可到达的导航属性一并跟踪。
    ///     用于通过 <see cref="IRepository{TEntity,TKey}.NoTrackingQueryable" /> 查出实体后再修改的场景。
    ///     <para>应在修改之前调用：基于变更跟踪的实现以调用时的属性值作为修改前的状态，已经修改过的实体请改用 <see cref="Update(TEntity)" />。</para>
    /// </summary>
    /// <param name="entity">要跟踪的实体。</param>
    /// <returns>被跟踪的实体。</returns>
    TEntity Attach(TEntity entity);

    /// <summary>
    ///     暂存一个修改后的实体，调用 <see cref="IUnitOfWork.SaveEntitiesAsync" /> 或 <see cref="IUnitOfWork.SaveChangesAsync" /> 后才会写入数据库。
    ///     <para>基于变更跟踪的实现（例如 EF Core）中，已跟踪的实体被修改后不需要调用此方法；
    ///     未跟踪的实体会被整体标记为已修改，所有属性都会被更新。</para>
    /// </summary>
    /// <param name="entity">要更新的实体。</param>
    /// <returns>被更新的实体。</returns>
    TEntity Update(TEntity entity);

    /// <summary>
    ///     暂存一个删除操作（硬删除），调用 <see cref="IUnitOfWork.SaveEntitiesAsync" /> 或 <see cref="IUnitOfWork.SaveChangesAsync" /> 后才会写入数据库。
    ///     需要软删除时请使用 <see cref="Delete(TEntity,bool)" />。
    /// </summary>
    /// <param name="entity">要删除的实体。</param>
    /// <returns>被删除的实体。</returns>
    TEntity Delete(TEntity entity);

    /// <summary>
    ///     暂存一个删除操作，调用 <see cref="IUnitOfWork.SaveEntitiesAsync" /> 或 <see cref="IUnitOfWork.SaveChangesAsync" /> 后才会写入数据库。
    /// </summary>
    /// <param name="entity">要删除的实体。</param>
    /// <param name="softDelete">是否软删除，默认 <c>true</c>；软删除要求实体继承 <see cref="Entity" />。</param>
    /// <returns>被删除的实体。</returns>
    /// <exception cref="InvalidOperationException"><paramref name="softDelete" /> 为 <c>true</c> 且实体未继承 <see cref="Entity" />。</exception>
    TEntity Delete(TEntity entity, bool softDelete);
}
