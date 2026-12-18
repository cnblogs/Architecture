using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
/// Defines a cursor paged model query handler.
/// </summary>
/// <typeparam name="TQuery">The type of the query.</typeparam>
/// <typeparam name="TModel">The type of the model</typeparam>
public interface ICursorPagedModelQueryHandler<TQuery, TModel> : ICursorPagedQueryHandler<TQuery, TModel>
    where TQuery : ICursorPagedModelQuery<TModel>
    where TModel : IModel;
