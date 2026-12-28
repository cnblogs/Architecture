using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using MongoDB.Driver;

namespace Cnblogs.Architecture.Ddd.Infrastructure.MongoDb;

/// <summary>
///     <see cref="MongoContext" /> 中一种实体类型的待写入集合。
/// </summary>
internal interface IPendingSet
{
    /// <summary>
    ///     是否没有待写入的内容。
    /// </summary>
    bool IsEmpty { get; }

    /// <summary>
    ///     取出所有待写入实体的领域事件并清空，同时为这些实体调用 <see cref="EntityBase.BeforeUpdate" />。
    ///     取出后必须紧接着写入，否则这些事件会丢失。
    /// </summary>
    /// <param name="into">用于接收领域事件的列表。</param>
    void TakeDomainEvents(List<IDomainEvent> into);

    /// <summary>
    ///     写入待写入的内容并清空集合。
    /// </summary>
    /// <param name="session">事务会话，为 <c>null</c> 时不使用事务。</param>
    /// <param name="cancellationToken"><see cref="CancellationToken" />。</param>
    /// <returns>更改的行数。</returns>
    Task<int> WriteAsync(IClientSessionHandle? session, CancellationToken cancellationToken);

    /// <summary>
    ///     丢弃所有待写入的内容。
    /// </summary>
    void Clear();
}
