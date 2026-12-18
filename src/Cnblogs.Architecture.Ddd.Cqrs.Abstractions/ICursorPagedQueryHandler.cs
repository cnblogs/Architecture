using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     Represents the handler for <see cref="ICursorPagedQuery{TElement}" />.
/// </summary>
/// <typeparam name="TQuery">The <see cref="ICursorPagedQuery{TElement}" /> to handle.</typeparam>
/// <typeparam name="TView">The type for each item in <see cref="CursorPagedList{T}"/>.</typeparam>
public interface ICursorPagedQueryHandler<TQuery, TView> : IListQueryHandler<TQuery, CursorPagedList<TView>>
    where TQuery : ICursorPagedQuery<TView>;
