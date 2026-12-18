using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.EntityFramework;

/// <summary>
///     Handle cursor paged query with EF Core.
/// </summary>
/// <typeparam name="TQuery">The query parameters type</typeparam>
/// <typeparam name="TEntity">The entity to query.</typeparam>
/// <typeparam name="TModel">The type to map to.</typeparam>
public abstract class EfCursorPagedModelQueryHandler<TQuery, TEntity, TModel>
    : EfCursorPagedQueryHandler<TQuery, TEntity, TModel>,
        ICursorPagedModelQueryHandler<TQuery, TModel>
    where TModel : IModel
    where TQuery : ICursorPagedModelQuery<TModel>;
