using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     Represents a <see cref="ICursorPagedQuery{TElement}"/> with paged results.
/// </summary>
/// <typeparam name="TModel">The model to query.</typeparam>
public interface ICursorPagedModelQuery<TModel> : ICursorPagedQuery<TModel>
    where TModel : IModel;
