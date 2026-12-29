using System.Linq.Expressions;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Cnblogs.Architecture.Ddd.Infrastructure.EntityFramework;

/// <summary>
///     仓储基类。
/// </summary>
/// <typeparam name="TContext">用于实际存储的 <see cref="DbContext" />。</typeparam>
/// <typeparam name="TEntity">该类管理的实体。</typeparam>
/// <typeparam name="TKey"><typeparamref name="TEntity" /> 的主键。</typeparam>
public abstract class BaseRepository<TContext, TEntity, TKey>
    : INavigationRepository<TEntity, TKey>, IUnitOfWork<TEntity, TKey>, ISqlRepository<TEntity, TKey>
    where TContext : DbContext
    where TEntity : EntityBase, IEntity<TKey>, IAggregateRoot
    where TKey : IComparable<TKey>
{
    /// <summary>
    ///     领域事件派发的最大轮数。每轮派发后处理器可能产生新的事件，达到上限后仍有新事件通常意味着处理器之间互相触发事件形成了循环。
    /// </summary>
    private const int MaxDomainEventDispatchRounds = 10;

    private readonly IMediator _mediator;

    /// <summary>
    ///     初始化仓储类。
    /// </summary>
    /// <param name="mediator">领域事件总线。</param>
    /// <param name="context"><see cref="DbContext" />。</param>
    protected BaseRepository(IMediator mediator, TContext context)
    {
        Context = context;
        _mediator = mediator;
    }

    /// <summary>
    ///     底层 DbContext。
    /// </summary>
    protected TContext Context { get; }

    /// <inheritdoc />
    public IQueryable<TEntity> NoTrackingQueryable => GetNoTrackingQueryable<TEntity>();

    /// <inheritdoc />
    public IUnitOfWork<TEntity, TKey> UnitOfWork => this;

    /// <inheritdoc />
    public Task<List<TEntity>> GetRangeAsync(IEnumerable<TKey> keys)
    {
        return Context.Set<TEntity>().Where(x => keys.Contains(x.Id)).ToListAsync();
    }

    /// <inheritdoc />
    public IQueryable<T> GetNoTrackingQueryable<T>()
        where T : class
    {
        return Context.Set<T>().AsNoTracking();
    }

    /// <inheritdoc />
    public async Task<TEntity> AddAsync(TEntity entity)
    {
        await Context.AddAsync(entity);
        await SaveChangesAndDispatchDomainEventsAsync();
        return entity;
    }

    /// <inheritdoc />
    public async Task<TEnumerable> AddRangeAsync<TEnumerable>(TEnumerable entities)
        where TEnumerable : IEnumerable<TEntity>
    {
        await Context.AddRangeAsync(entities);
        await SaveChangesAndDispatchDomainEventsAsync();
        return entities;
    }

    /// <inheritdoc />
    public async Task<TEntity> DeleteAsync(TEntity entity, bool softDelete = true)
    {
        if (softDelete == false)
        {
            Context.Remove(entity);
            await SaveChangesAndDispatchDomainEventsAsync();
            return entity;
        }

        if (entity is not Entity ent)
        {
            throw new InvalidOperationException("The given entity is not soft-deletable");
        }

        // 实体可能未被跟踪（例如由外部构造），Attach 后修改 Deleted 才会生成 UPDATE。
        Context.Attach(entity);
        ent.Deleted = true;
        await SaveChangesAndDispatchDomainEventsAsync();

        // Deleted 状态的实体在 SaveChanges 后会被 EF 自动解除跟踪，软删除保持同样的行为。
        Context.Entry(entity).State = EntityState.Detached;
        return entity;
    }

    /// <inheritdoc />
    public async Task<List<TEntity>> DeleteRangeAsync(IEnumerable<TEntity> entities, bool softDelete = true)
    {
        var list = entities as List<TEntity> ?? [.. entities];
        if (softDelete == false)
        {
            Context.RemoveRange(list);
            await SaveChangesAndDispatchDomainEventsAsync();
            return list;
        }

        if (list.Any(x => x is not Entity))
        {
            throw new InvalidOperationException("The given entity is not soft-deletable");
        }

        // 实体可能未被跟踪（例如由外部构造），Attach 后修改 Deleted 才会生成 UPDATE。
        Context.AttachRange(list);
        foreach (var ent in list.Cast<Entity>())
        {
            ent.Deleted = true;
        }

        await SaveChangesAndDispatchDomainEventsAsync();

        // Deleted 状态的实体在 SaveChanges 后会被 EF 自动解除跟踪，软删除保持同样的行为。
        foreach (var entity in list)
        {
            Context.Entry(entity).State = EntityState.Detached;
        }

        return list;
    }

    /// <inheritdoc cref="IRepository{TEntity,TKey}.GetAsync" />
    public async Task<TEntity?> GetAsync(TKey key)
    {
        return await Context.Set<TEntity>().FirstOrDefaultAsync(e => e.Id.Equals(key));
    }

    /// <inheritdoc />
    public async Task<TEntity?> GetAsync(TKey key, params Expression<Func<TEntity, object?>>[] includes)
    {
        return await Context.Set<TEntity>().AggregateIncludes(includes).FirstOrDefaultAsync(e => e.Id.Equals(key));
    }

    /// <inheritdoc />
    public async Task<TEntity?> GetAsync(TKey key, IEnumerable<string> includes)
    {
        return await Context.Set<TEntity>().AggregateIncludes(includes).FirstOrDefaultAsync(e => e.Id.Equals(key));
    }

    /// <inheritdoc />
    public Task<List<TEntity>> GetRangeAsync(
        IEnumerable<TKey> keys,
        params Expression<Func<TEntity, object?>>[] includes)
    {
        return Context.Set<TEntity>().Where(x => keys.Contains(x.Id)).AggregateIncludes(includes).ToListAsync();
    }

    /// <inheritdoc />
    public Task<List<TEntity>> GetRangeAsync(IEnumerable<TKey> keys, IEnumerable<string> includes)
    {
        return Context.Set<TEntity>().Where(x => keys.Contains(x.Id)).AggregateIncludes(includes).ToListAsync();
    }

    /// <inheritdoc />
    public async Task<TEntity> UpdateAsync(TEntity entity)
    {
        await SaveChangesAndDispatchDomainEventsAsync();
        return entity;
    }

    /// <inheritdoc />
    public async Task<IEnumerable<TEntity>> UpdateRangeAsync(IEnumerable<TEntity> entities)
    {
        await SaveChangesAndDispatchDomainEventsAsync();
        return entities;
    }

    /// <inheritdoc />
    public TEntity Add(TEntity entity)
    {
        Context.Add(entity);
        return entity;
    }

    /// <inheritdoc />
    public TEntity Attach(TEntity entity)
    {
        Context.Attach(entity);
        return entity;
    }

    /// <inheritdoc />
    public TEntity Update(TEntity entity)
    {
        Context.Update(entity);
        return entity;
    }

    /// <inheritdoc />
    public TEntity Delete(TEntity entity)
    {
        Context.Remove(entity);
        return entity;
    }

    /// <inheritdoc />
    public TEntity Delete(TEntity entity, bool softDelete)
    {
        if (softDelete == false)
        {
            return Delete(entity);
        }

        if (entity is not Entity ent)
        {
            throw new InvalidOperationException("The given entity is not soft-deletable");
        }

        // 实体可能未被跟踪（例如由外部构造），Attach 后修改 Deleted 才会生成 UPDATE。
        Context.Attach(entity);
        ent.Deleted = true;
        return entity;
    }

    /// <inheritdoc />
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var state = DomainEventDispatchState.Get(Context);
        if (state.IsDispatching)
        {
            // 处理器内再次保存：即将被硬删除的实体在保存后会解除跟踪，它们的事件需要留给外层循环派发。
            state.PendingDomainEvents.AddRange(TakeDomainEventsOfDeletedEntries());
        }

        CallBeforeUpdate();
        return await Context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> SaveEntitiesAsync(CancellationToken cancellationToken = default)
    {
        var state = DomainEventDispatchState.Get(Context);
        if (state.IsDispatching)
        {
            return await SaveChangesAsync(cancellationToken);
        }

        // 记录本次写入过的实体：保存后 EF 会把写入的值当作原始值接受，事务回滚后无法再恢复，只能解除跟踪。
        var writtenEntities = new HashSet<object>();
        try
        {
            if (Context.Database.IsRelational() == false)
            {
                // 不支持事务的提供程序（例如 InMemory）退化为逐轮提交。
                return await SaveAndDispatchDomainEventsAsync(state, cancellationToken, writtenEntities);
            }

            // 通过执行策略执行，开启了 EnableRetryOnFailure 的上下文才能使用事务。
            return await Context.Database.CreateExecutionStrategy()
                .ExecuteAsync(ct => SaveInTransactionAsync(state, writtenEntities, ct), cancellationToken);
        }
        catch
        {
            // 事务已经回滚，内存中的更改也要丢弃：事件已经派发过，之后的保存不能把它们再写进去。
            DiscardChanges();
            Detach(writtenEntities);
            throw;
        }
    }

    private void Detach(HashSet<object> entities)
    {
        foreach (var entry in Context.ChangeTracker.Entries().Where(x => entities.Contains(x.Entity)).ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    /// <inheritdoc />
    public void DiscardChanges()
    {
        foreach (var entry in Context.ChangeTracker.Entries().ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    // 尚未写入的实体直接解除跟踪。
                    entry.State = EntityState.Detached;
                    break;
                case EntityState.Modified:
                case EntityState.Deleted:
                    entry.CurrentValues.SetValues(entry.OriginalValues);
                    entry.State = EntityState.Unchanged;
                    break;
            }

            if (entry.Entity is IDomainEventSource domainEventSource)
            {
                domainEventSource.ClearDomainEvents();
            }
        }

        DomainEventDispatchState.Get(Context).PendingDomainEvents.Clear();
    }

    /// <summary>
    ///     发送领域事件之前执行，可用于持久化领域事件（outbox），记录日志等。
    ///     此时本轮的更改已经保存但尚未提交，写入 <see cref="Context" /> 的内容会在下一轮保存时与处理器的改动一起提交。
    /// </summary>
    /// <param name="domainEvents">即将发送的领域事件。</param>
    /// <returns></returns>
    protected virtual Task BeforeDispatchDomainEventsAsync(IReadOnlyList<IDomainEvent> domainEvents)
    {
        return Task.CompletedTask;
    }

    private async Task<int> SaveInTransactionAsync(
        DomainEventDispatchState state,
        HashSet<object> writtenEntities,
        CancellationToken cancellationToken)
    {
        // 调用方已经开启事务时加入，否则开启一个，只提交自己开启的事务。
        await using var transaction = Context.Database.CurrentTransaction is null
            ? await Context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var rows = await SaveAndDispatchDomainEventsAsync(state, cancellationToken, writtenEntities);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return rows;
    }

    /// <summary>
    ///     仓储即时方法使用的保存：不开启事务，每轮 <see cref="SaveChangesAsync" /> 自行提交。
    /// </summary>
    private async Task SaveChangesAndDispatchDomainEventsAsync()
    {
        var state = DomainEventDispatchState.Get(Context);
        if (state.IsDispatching)
        {
            await SaveChangesAsync();
            return;
        }

        await SaveAndDispatchDomainEventsAsync(state, CancellationToken.None);
    }

    private async Task<int> SaveAndDispatchDomainEventsAsync(
        DomainEventDispatchState state,
        CancellationToken cancellationToken,
        HashSet<object>? writtenEntities = null)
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

                // 即将被硬删除的实体在保存后会解除跟踪，它们的事件需要在保存前取出。
                var domainEvents = TakeDomainEventsOfDeletedEntries();
                if (writtenEntities is not null)
                {
                    foreach (var entry in Context.ChangeTracker.Entries())
                    {
                        if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                        {
                            writtenEntities.Add(entry.Entity);
                        }
                    }
                }

                rows += await SaveChangesAsync(cancellationToken);
                // 保存后才读取领域事件，延迟生成的事件此时才能拿到数据库分配的主键。
                domainEvents.AddRange(ExtractDomainEvents());
                domainEvents.AddRange(state.PendingDomainEvents);
                state.PendingDomainEvents.Clear();
                if (domainEvents.Count == 0)
                {
                    return rows;
                }

                await BeforeDispatchDomainEventsAsync(domainEvents);
                state.IsDispatching = true;
                try
                {
                    await _mediator.DispatchDomainEventsAsync(domainEvents, cancellationToken);
                }
                finally
                {
                    state.IsDispatching = false;
                }
            }
        }
        catch
        {
            state.PendingDomainEvents.Clear();
            throw;
        }
    }

    private List<IDomainEvent> TakeDomainEventsOfDeletedEntries()
    {
        List<IDomainEvent>? domainEvents = null;
        foreach (var entry in Context.ChangeTracker.Entries<IDomainEventSource>())
        {
            if (entry.State != EntityState.Deleted)
            {
                continue;
            }

            var events = entry.Entity.DomainEvents;
            if (events is not { Count: > 0 })
            {
                continue;
            }

            // 得到的是内部列表的只读视图，必须先复制再清空。
            (domainEvents ??= []).AddRange(events);
            entry.Entity.ClearDomainEvents();
        }

        return domainEvents ?? [];
    }

    private List<IDomainEvent> ExtractDomainEvents()
    {
        List<IDomainEvent>? domainEvents = null;
        foreach (var entry in Context.ChangeTracker.Entries<IDomainEventSource>())
        {
            // 每个实体只读取一次，延迟生成的事件在此时才构造；得到的是内部列表的只读视图，必须先复制再清空。
            var events = entry.Entity.DomainEvents;
            if (events is not { Count: > 0 })
            {
                continue;
            }

            (domainEvents ??= []).AddRange(events);
            entry.Entity.ClearDomainEvents();
        }

        return domainEvents ?? [];
    }

    private void CallBeforeUpdate()
    {
        var domainEntities = Context.ChangeTracker
            .Entries<EntityBase>()
            .Where(x => x.State != EntityState.Unchanged)
            .ToList();
        domainEntities.ForEach(x => x.Entity.BeforeUpdate());
    }

    /// <inheritdoc />
    public IQueryable<TEntity> SqlQuery(string sql, params object[] parameters)
    {
        return Context.Set<TEntity>().FromSqlRaw(sql, parameters);
    }

    /// <inheritdoc />
    public IQueryable<T> SqlQuery<T>(string sql, params object[] parameters)
    {
        return Context.Database.SqlQueryRaw<T>(sql, parameters);
    }

    /// <inheritdoc />
    public Task<int> ExecuteSqlAsync(string sql, params object[] parameters)
    {
        return Context.Database.ExecuteSqlRawAsync(sql, parameters);
    }
}
