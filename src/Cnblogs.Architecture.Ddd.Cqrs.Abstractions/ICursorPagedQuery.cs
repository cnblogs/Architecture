using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     Represents a query with cursor paged results, the order of items is decided by the cursor keys of its handler.
/// </summary>
/// <typeparam name="TElement">The type for each item in results.</typeparam>
public interface ICursorPagedQuery<TElement> : IListQuery<CursorPagedList<TElement>>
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
