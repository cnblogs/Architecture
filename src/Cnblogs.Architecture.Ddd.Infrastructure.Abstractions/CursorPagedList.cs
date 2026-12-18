using System.Collections;
using System.Text.Json.Serialization;

namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     游标分页列表。
/// </summary>
/// <typeparam name="T">包含的元素类型。</typeparam>
public record CursorPagedList<T> : ICursorPagedList
{
    /// <summary>
    ///     创建一个空的 <see cref="CursorPagedList{T}" /> 实例。
    /// </summary>
    public CursorPagedList()
        : this([], null, null, 0)
    {
    }

    /// <summary>
    ///     创建一个新的游标分页列表。
    /// </summary>
    /// <param name="items">当前页的元素。</param>
    /// <param name="nextCursor">下一页的游标，没有下一页时为 <c>null</c>。</param>
    /// <param name="prevCursor">上一页的游标，没有上一页时为 <c>null</c>。</param>
    /// <param name="totalCount">元素总数，总数未知时为 <c>null</c>。</param>
    [JsonConstructor]
    public CursorPagedList(
        IReadOnlyCollection<T> items,
        string? nextCursor,
        string? prevCursor,
        int? totalCount)
    {
        Items = items;
        NextCursor = nextCursor;
        HasNext = nextCursor != null;
        PrevCursor = prevCursor;
        HasPrev = prevCursor != null;
        TotalCount = totalCount;
    }

    /// <summary>
    ///     当前页的元素。
    /// </summary>
    public IReadOnlyCollection<T> Items { get; init; }

    /// <summary>
    ///     下一页的游标，作为 <c>cursor</c> 回传得到下一页，没有下一页时为 <c>null</c>。
    /// </summary>
    public string? NextCursor { get; init; }

    /// <summary>
    ///     是否还有下一页。它会被序列化，所以在省略 <c>null</c> 值的场景（如 MCP）里，
    ///     不需要靠 <see cref="NextCursor" /> 是否存在来判断是否继续取下一页。
    /// </summary>
    public bool HasNext { get; }

    /// <summary>
    ///     上一页的游标，作为 <c>cursor</c> 回传得到上一页，没有上一页时为 <c>null</c>。
    /// </summary>
    public string? PrevCursor { get; init; }

    /// <summary>
    ///     是否还有上一页，与 <see cref="HasNext" /> 对称。
    /// </summary>
    public bool HasPrev { get; }

    /// <summary>
    ///     元素总数，总数未知时为 <c>null</c>。
    /// </summary>
    public int? TotalCount { get; init; }

    /// <inheritdoc />
    public IEnumerable GetItems()
    {
        return Items;
    }
}
