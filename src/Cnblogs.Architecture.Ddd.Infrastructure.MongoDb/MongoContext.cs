using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using MongoDB.Driver;

namespace Cnblogs.Architecture.Ddd.Infrastructure.MongoDb;

/// <summary>
///     用于与数据库交互的上下文，使用方法类似于 DbContext。待写入的更改保存在上下文上，
///     因此同一个上下文作用域内所有仓储暂存的更改都在同一个事务中提交。
/// </summary>
public abstract class MongoContext
{
    private readonly IMongoContextOptions _options;
    private readonly IMongoDatabase _database;
    private readonly Dictionary<Type, IPendingSet> _pendingSets = [];
    private IClientSessionHandle? _transaction;

    /// <summary>
    ///     创建一个 MongoContext
    /// </summary>
    /// <param name="options"><see cref="MongoContextOptions"/>。</param>
    public MongoContext(IMongoContextOptions options)
    {
        _options = options;
        _database = _options.GetDatabase();
    }

    /// <summary>
    ///     是否有领域事件处理器正在执行。此时再次保存只写入待写入集合，领域事件留给外层循环统一派发。
    /// </summary>
    internal bool IsDispatching { get; set; }

    /// <summary>
    ///     领域事件处理器执行期间取出的领域事件，等待外层循环派发。
    /// </summary>
    internal List<IDomainEvent> PendingDomainEvents { get; } = [];

    /// <summary>
    ///     是否已有开启的事务。
    /// </summary>
    internal bool HasTransaction => _transaction is not null;

    /// <summary>
    ///     获取实体对应的 <see cref="IMongoCollection{TEntity}"/>。
    /// </summary>
    /// <typeparam name="TEntity">实体类型。</typeparam>
    /// <returns></returns>
    public IMongoCollection<TEntity> Set<TEntity>()
        => _database.GetCollection<TEntity>(_options.ResolveCollection<TEntity>());

    /// <summary>
    ///     初始化 MongoContext，进行 Bson 配置等。
    /// </summary>
    public void Init()
    {
        var builder = new MongoModelBuilder(_options);
        ConfigureModels(builder);
    }

    /// <summary>
    ///     会在程序启动时调用，配置实体映射。
    /// </summary>
    /// <param name="builder">配置器。</param>
    protected abstract void ConfigureModels(MongoModelBuilder builder);

    /// <summary>
    ///     获取 <typeparamref name="TEntity" /> 的待写入集合，不存在时创建。
    /// </summary>
    /// <typeparam name="TEntity">实体类型。</typeparam>
    /// <typeparam name="TKey">主键类型。</typeparam>
    /// <returns>待写入集合。</returns>
    internal PendingSet<TEntity, TKey> GetPendingSet<TEntity, TKey>()
        where TEntity : EntityBase, IEntity<TKey>
        where TKey : IComparable<TKey>
    {
        if (_pendingSets.TryGetValue(typeof(TEntity), out var pendingSet))
        {
            return (PendingSet<TEntity, TKey>)pendingSet;
        }

        var set = new PendingSet<TEntity, TKey>(Set<TEntity>());
        _pendingSets.Add(typeof(TEntity), set);
        return set;
    }

    /// <summary>
    ///     取出所有待写入实体的领域事件并清空。
    /// </summary>
    /// <param name="into">用于接收领域事件的列表。</param>
    internal void TakePendingDomainEvents(List<IDomainEvent> into)
    {
        foreach (var pendingSet in _pendingSets.Values)
        {
            pendingSet.TakeDomainEvents(into);
        }
    }

    /// <summary>
    ///     开启事务。已有事务时直接加入，不在这里开启。
    /// </summary>
    /// <param name="cancellationToken"><see cref="CancellationToken" />。</param>
    /// <returns>是否由本次调用开启事务，只有开启者才能提交和结束事务。</returns>
    internal async Task<bool> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        if (HasTransaction)
        {
            return false;
        }

        await StartTransactionAsync(cancellationToken);
        return true;
    }

    /// <summary>
    ///     提交当前事务。
    /// </summary>
    /// <param name="cancellationToken"><see cref="CancellationToken" />。</param>
    /// <returns></returns>
    internal Task CommitTransactionAsync(CancellationToken cancellationToken)
    {
        return _transaction is null ? Task.CompletedTask : _transaction.CommitTransactionAsync(cancellationToken);
    }

    /// <summary>
    ///     结束当前事务并释放会话，尚未提交的事务会被回滚。
    /// </summary>
    /// <returns></returns>
    internal async Task EndTransactionAsync()
    {
        if (_transaction is null)
        {
            return;
        }

        var transaction = _transaction;
        _transaction = null;
        if (transaction.IsInTransaction)
        {
            await transaction.AbortTransactionAsync();
        }

        transaction.Dispose();
    }

    /// <summary>
    ///     写入所有待写入集合并清空它们。当前有事务时在事务中写入，否则直接写入。
    /// </summary>
    /// <param name="cancellationToken"><see cref="CancellationToken" />。</param>
    /// <returns>更改的行数。</returns>
    internal async Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        var rows = 0;
        foreach (var pendingSet in _pendingSets.Values.Where(x => x.IsEmpty == false))
        {
            rows += await pendingSet.WriteAsync(_transaction, cancellationToken);
        }

        return rows;
    }

    /// <summary>
    ///     丢弃所有待写入的内容，内存中的实体对象保持不变。
    /// </summary>
    internal void DiscardChanges()
    {
        foreach (var pendingSet in _pendingSets.Values)
        {
            pendingSet.Clear();
        }

        PendingDomainEvents.Clear();
    }

    private async Task StartTransactionAsync(CancellationToken cancellationToken)
    {
        var session = await _database.Client.StartSessionAsync(null, cancellationToken);
        session.StartTransaction();
        _transaction = session;
    }
}
