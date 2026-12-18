using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.MongoDb;

/// <summary>
///     使用 MongoDb 进行游标分页查询。
/// </summary>
/// <typeparam name="TQuery">查询参数。</typeparam>
/// <typeparam name="TEntity">实体类型。</typeparam>
/// <typeparam name="TModel">视图类型。</typeparam>
public abstract class MongoCursorPagedModelQueryHandler<TQuery, TEntity, TModel>
    : MongoCursorPagedQueryHandler<TQuery, TEntity, TModel>, ICursorPagedModelQueryHandler<TQuery, TModel>
    where TQuery : ICursorPagedModelQuery<TModel>
    where TModel : IModel
{
}
