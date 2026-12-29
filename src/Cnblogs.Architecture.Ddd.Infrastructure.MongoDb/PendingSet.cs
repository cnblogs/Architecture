using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using MongoDB.Driver;

namespace Cnblogs.Architecture.Ddd.Infrastructure.MongoDb;

/// <summary>
///     <see cref="MongoContext" /> 中一种实体类型的待写入集合。
/// </summary>
/// <typeparam name="TEntity">实体类型。</typeparam>
/// <typeparam name="TKey">主键类型。</typeparam>
internal sealed class PendingSet<TEntity, TKey> : IPendingSet
    where TEntity : EntityBase, IEntity<TKey>
    where TKey : IComparable<TKey>
{
    // ReSharper disable once StaticMemberInGenericType
    private static readonly BulkWriteOptions OrderedWriteOptions = new() { IsOrdered = true };

    private readonly IMongoCollection<TEntity> _collection;
    private readonly Dictionary<TKey, TEntity> _toAdd = [];
    private readonly Dictionary<TKey, TEntity> _toUpdate = [];
    private readonly Dictionary<TKey, TEntity> _toDelete = [];

    /// <summary>
    ///     创建一个待写入集合。
    /// </summary>
    /// <param name="collection">实体所在的 <see cref="IMongoCollection{TDocument}" />。</param>
    public PendingSet(IMongoCollection<TEntity> collection)
    {
        _collection = collection;
    }

    /// <inheritdoc />
    public bool IsEmpty => _toAdd.Count == 0 && _toUpdate.Count == 0 && _toDelete.Count == 0;

    private int Count => _toAdd.Count + _toUpdate.Count + _toDelete.Count;

    /// <summary>
    ///     暂存一个新增的实体。
    /// </summary>
    /// <param name="entity">要新增的实体。</param>
    /// <returns>被新增的实体。</returns>
    /// <exception cref="InvalidOperationException">同一个主键已被暂存新增或更新。</exception>
    public TEntity Add(TEntity entity)
    {
        if (_toDelete.ContainsKey(entity.Id))
        {
            // delete then insert == replace
            _toDelete.Remove(entity.Id);
            Update(entity);
            return entity;
        }

        if (_toUpdate.ContainsKey(entity.Id))
        {
            // trying to add item with same key that been updated
            throw new InvalidOperationException($"Entity with same key has already been updated, key: {entity.Id}");
        }

        if (_toAdd.ContainsKey(entity.Id))
        {
            throw new InvalidOperationException($"Entity with same key has already been added, key: {entity.Id}");
        }

        _toAdd.Add(entity.Id, entity);
        return entity;
    }

    /// <summary>
    ///     暂存一个修改后的实体。
    /// </summary>
    /// <param name="entity">要修改的实体。</param>
    /// <returns>被修改的实体。</returns>
    /// <exception cref="InvalidOperationException">同一个主键已被暂存删除。</exception>
    public TEntity Update(TEntity entity)
    {
        if (_toDelete.ContainsKey(entity.Id))
        {
            // you can't delete item first then update it
            throw new InvalidOperationException($"Entity with same key has already been deleted, key: {entity.Id}");
        }

        _toUpdate[entity.Id] = entity;
        return entity;
    }

    /// <summary>
    ///     暂存一个删除操作。
    /// </summary>
    /// <param name="entity">要删除的实体。</param>
    /// <returns>被删除的实体。</returns>
    public TEntity Delete(TEntity entity)
    {
        if (_toAdd.ContainsKey(entity.Id))
        {
            // entity has not been inserted yet, just preventing it from been inserted.
            _toAdd.Remove(entity.Id);
            return entity;
        }

        _toDelete[entity.Id] = entity;
        return entity;
    }

    /// <inheritdoc />
    public void TakeDomainEvents(List<IDomainEvent> into)
    {
        foreach (var entity in _toAdd.Values.Concat(_toUpdate.Values).Concat(_toDelete.Values))
        {
            entity.BeforeUpdate();
            // 每个实体只读取一次；得到的是内部列表的只读视图，必须先复制再清空。
            var domainEvents = entity.DomainEvents;
            if (domainEvents is not { Count: > 0 })
            {
                continue;
            }

            into.AddRange(domainEvents);
            entity.ClearDomainEvents();
        }
    }

    /// <inheritdoc />
    public async Task<int> WriteAsync(IClientSessionHandle? session, CancellationToken cancellationToken)
    {
        if (IsEmpty)
        {
            return 0;
        }

        var count = Count;
        var operations = new List<WriteModel<TEntity>>(count);
        operations.AddRange(_toAdd.Values.Select(entity => new InsertOneModel<TEntity>(entity)));
        operations.AddRange(
            _toUpdate.Values.Select(
                e => new ReplaceOneModel<TEntity>(Builders<TEntity>.Filter.Eq(x => x.Id, e.Id), e)));
        if (_toDelete.Count > 0)
        {
            operations.Add(new DeleteManyModel<TEntity>(Builders<TEntity>.Filter.In(x => x.Id, _toDelete.Keys)));
        }

        if (session is null)
        {
            await _collection.BulkWriteAsync(operations, OrderedWriteOptions, cancellationToken);
        }
        else
        {
            await _collection.BulkWriteAsync(session, operations, OrderedWriteOptions, cancellationToken: cancellationToken);
        }

        Clear();
        return count;
    }

    /// <inheritdoc />
    public void Clear()
    {
        _toAdd.Clear();
        _toUpdate.Clear();
        _toDelete.Clear();
    }
}
