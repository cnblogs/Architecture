using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     A composition that wraps an existing pageable query as a cursor paged list.
/// </summary>
/// <typeparam name="TElement">The type for each item in results.</typeparam>
public interface ICursorPagedComposition<TElement> : IComposition<CursorPagedList<TElement>>
{
    /// <summary>
    ///     The maximum number of items to return, <c>null</c> returns all items and <c>0</c> returns the total count only.
    /// </summary>
    int? Limit { get; }

    /// <summary>
    ///     The cursor returned as <c>nextCursor</c> or <c>prevCursor</c> by the previous call, <c>null</c> to start from the first page.
    /// </summary>
    string? Cursor { get; }
}
