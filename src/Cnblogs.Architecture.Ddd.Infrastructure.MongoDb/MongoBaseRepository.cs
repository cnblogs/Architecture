using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using MediatR;
using MongoDB.Driver;

namespace Cnblogs.Architecture.Ddd.Infrastructure.MongoDb;

/// <summary>
///     MongoDb Repository 基础实现类。待写入的更改保存在 <see cref="Context" /> 上，
///     同一个上下文作用域内的仓储在同一个事务中提交。
/// </summary>
/// <typeparam name="TContext">MongoContext 类型。</typeparam>
/// <typeparam name="TEntity">实体类型。</typeparam>
/// <typeparam name="TKey">主键类型。</typeparam>
public class MongoBaseRepository<TContext, TEntity, TKey> : IRepository<TEntity, TKey>, IUnitOfWork<TEntity, TKey>
    where TContext : MongoContext
    where TEntity : EntityBase, IEntity<TKey>, IAggregateRoot
    where TKey : IComparable<TKey>
{
    /// <summary>
    ///     领域事件派发的最大轮数。每轮派发后处理器可能产生新的事件，达到上限后仍有新事件通常意味着处理器之间互相触发事件形成了循环。
    /// </summary>
    private const int MaxDomainEventDispatchRounds = 10;

    private readonly IMediator _mediator;

    /// <summary>
    ///     生成一个 <see cref="MongoBaseRepository{TContext,TEntity,TKey}"/>
    /// </summary>
    /// <param name="context">实体所在的 MongoContext。</param>
    /// <param name="mediator">事件发布总线。</param>
    public MongoBaseRepository(TContext context, IMediator mediator)
    {
        Context = context;
        _mediator = mediator;
    }

    /// <summary>
    ///     底层数据库上下文。
    /// </summary>
    public TContext Context { get; }

    /// <inheritdoc />
    public IQueryable<TEntity> NoTrackingQueryable => Context.Set<TEntity>().AsQueryable();

    /// <inheritdoc />
    public IUnitOfWork<TEntity, TKey> UnitOfWork => this;

    private PendingSet<TEntity, TKey> PendingSet => Context.GetPendingSet<TEntity, TKey>();

    /// <inheritdoc />
    public async Task<TEntity> AddAsync(TEntity entity)
    {
        PendingSet.Add(entity);
        await SaveChangesAndDispatchDomainEventsAsync();
        return entity;
    }

    /// <inheritdoc />
    public async Task<TEnumerable> AddRangeAsync<TEnumerable>(TEnumerable entities)
        where TEnumerable : IEnumerable<TEntity>
    {
        var list = entities.ToList();
        EnsureUniqueKeys(list);
        foreach (var entity in list)
        {
            PendingSet.Add(entity);
        }

        await SaveChangesAndDispatchDomainEventsAsync();
        return entities;
    }

    /// <inheritdoc />
    public async Task<TEntity> DeleteAsync(TEntity entity, bool softDelete = true)
    {
        StageDelete(entity, softDelete);
        await SaveChangesAndDispatchDomainEventsAsync();
        return entity;
    }

    /// <inheritdoc />
    public async Task<List<TEntity>> DeleteRangeAsync(IEnumerable<TEntity> entities, bool softDelete = true)
    {
        var list = entities as List<TEntity> ?? [.. entities];
        if (softDelete && list.Any(x => x is not Entity))
        {
            throw new InvalidOperationException("The given entity is not soft-deletable");
        }

        EnsureUniqueKeys(list);
        foreach (var entity in list)
        {
            StageDelete(entity, softDelete);
        }

        await SaveChangesAndDispatchDomainEventsAsync();
        return list;
    }

    /// <inheritdoc cref="IRepository{TEntity,TKey}.GetAsync" />
    public async Task<TEntity?> GetAsync(TKey key)
    {
        return await Context.Set<TEntity>().Find(Builders<TEntity>.Filter.Eq(x => x.Id, key)).FirstOrDefaultAsync();
    }

    /// <inheritdoc />
    public async Task<List<TEntity>> GetRangeAsync(IEnumerable<TKey> keys)
    {
        return await Context.Set<TEntity>().Find(Builders<TEntity>.Filter.In(x => x.Id, keys)).ToListAsync();
    }

    /// <inheritdoc />
    public IQueryable<T> GetNoTrackingQueryable<T>()
        where T : class
    {
        return Context.Set<T>().AsQueryable();
    }

    /// <inheritdoc />
    public async Task<TEntity> UpdateAsync(TEntity entity)
    {
        PendingSet.Update(entity);
        await SaveChangesAndDispatchDomainEventsAsync();
        return entity;
    }

    /// <inheritdoc />
    public async Task<IEnumerable<TEntity>> UpdateRangeAsync(IEnumerable<TEntity> entities)
    {
        var list = entities.ToList();
        EnsureUniqueKeys(list);
        foreach (var entity in list)
        {
            PendingSet.Update(entity);
        }

        await SaveChangesAndDispatchDomainEventsAsync();
        return list;
    }

    /// <summary>
    ///     待写入集合按主键组织，同一批次内主键重复的实体会互相覆盖，这里提前报错而不是静默丢弃。
    /// </summary>
    private static void EnsureUniqueKeys(List<TEntity> entities)
    {
        if (entities.Select(x => x.Id).Distinct().Count() != entities.Count)
        {
            throw new InvalidOperationException("Entities in the range must have unique keys");
        }
    }

    /// <summary>
    ///     发送领域事件之前执行，可用于持久化领域事件，记录日志等。此时本轮的更改已经写入但尚未提交。
    /// </summary>
    /// <param name="domainEvents">即将发送的领域事件。</param>
    /// <returns></returns>
    protected virtual Task BeforeDispatchDomainEventsAsync(IReadOnlyCollection<IDomainEvent> domainEvents)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public TEntity Add(TEntity entity)
    {
        return PendingSet.Add(entity);
    }

    /// <inheritdoc />
    public TEntity Attach(TEntity entity)
    {
        // 没有变更跟踪，保存时整条替换。
        return PendingSet.Update(entity);
    }

    /// <inheritdoc />
    public TEntity Update(TEntity entity)
    {
        return PendingSet.Update(entity);
    }

    /// <inheritdoc />
    public TEntity Delete(TEntity entity)
    {
        return PendingSet.Delete(entity);
    }

    /// <inheritdoc />
    public TEntity Delete(TEntity entity, bool softDelete)
    {
        return StageDelete(entity, softDelete);
    }

    private TEntity StageDelete(TEntity entity, bool softDelete)
    {
        if (softDelete == false)
        {
            return PendingSet.Delete(entity);
        }

        if (entity is not Entity ent)
        {
            throw new InvalidOperationException("The given entity is not soft-deletable");
        }

        ent.Deleted = true;
        return PendingSet.Update(entity);
    }

    /// <inheritdoc />
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        if (Context.IsDispatching)
        {
            return await SaveInDispatchAsync(cancellationToken);
        }

        var ownsTransaction = await Context.BeginTransactionAsync(cancellationToken);
        try
        {
            var rows = await Context.SaveChangesAsync(cancellationToken);
            await Context.CommitTransactionAsync(cancellationToken);
            return rows;
        }
        finally
        {
            if (ownsTransaction)
            {
                await Context.EndTransactionAsync();
            }
        }
    }

    /// <inheritdoc />
    public async Task<int> SaveEntitiesAsync(CancellationToken cancellationToken = default)
    {
        if (Context.IsDispatching)
        {
            return await SaveInDispatchAsync(cancellationToken);
        }

        var ownsTransaction = await Context.BeginTransactionAsync(cancellationToken);
        try
        {
            var rows = await SaveAndDispatchDomainEventsAsync(cancellationToken);
            await Context.CommitTransactionAsync(cancellationToken);
            return rows;
        }
        catch
        {
            // 事务已经回滚，处理器暂存的更改也要丢弃，不能留给之后的保存写入。
            Context.DiscardChanges();
            throw;
        }
        finally
        {
            if (ownsTransaction)
            {
                await Context.EndTransactionAsync();
            }
        }
    }

    /// <inheritdoc />
    public void DiscardChanges()
    {
        Context.DiscardChanges();
    }

    /// <summary>
    ///     处理器内再次保存：加入当前事务，只写入待写入集合。写入后集合会被清空，事件需要留给外层循环派发。
    /// </summary>
    private async Task<int> SaveInDispatchAsync(CancellationToken cancellationToken)
    {
        Context.TakePendingDomainEvents(Context.PendingDomainEvents);
        return await Context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    ///     仓储即时方法使用的保存：不开启事务。
    /// </summary>
    private async Task SaveChangesAndDispatchDomainEventsAsync()
    {
        if (Context.IsDispatching)
        {
            await SaveInDispatchAsync(CancellationToken.None);
            return;
        }

        await SaveAndDispatchDomainEventsAsync(CancellationToken.None);
    }

    private async Task<int> SaveAndDispatchDomainEventsAsync(CancellationToken cancellationToken)
    {
        var rows = 0;
        try
        {
            for (var round = 0; ; round++)
            {
                if (round >= MaxDomainEventDispatchRounds)
                {
                    throw new InvalidOperationException(
                        $"领域事件派发达到 {MaxDomainEventDispatchRounds} 轮后仍有新的事件，可能是处理器之间互相触发事件形成了循环。");
                }

                // 写入后待写入集合会被清空，事件需要在写入前取出；主键由应用生成，此时取出的事件已经带有主键。
                var domainEvents = new List<IDomainEvent>();
                Context.TakePendingDomainEvents(domainEvents);
                rows += await Context.SaveChangesAsync(cancellationToken);
                domainEvents.AddRange(Context.PendingDomainEvents);
                Context.PendingDomainEvents.Clear();
                if (domainEvents.Count == 0)
                {
                    return rows;
                }

                await BeforeDispatchDomainEventsAsync(domainEvents);
                Context.IsDispatching = true;
                try
                {
                    await _mediator.DispatchDomainEventsAsync(domainEvents, cancellationToken);
                }
                finally
                {
                    Context.IsDispatching = false;
                }
            }
        }
        catch
        {
            Context.PendingDomainEvents.Clear();
            throw;
        }
    }
}
