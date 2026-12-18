using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     Handler for <see cref="ICursorPagedComposition{TElement}" />.
/// </summary>
/// <typeparam name="TComposition">The type of composition to handle.</typeparam>
/// <typeparam name="TElement">The type for each item in results.</typeparam>
public interface ICursorPagedCompositionHandler<TComposition, TElement>
    : ICompositionHandler<TComposition, CursorPagedList<TElement>>
    where TComposition : ICursorPagedComposition<TElement>;
