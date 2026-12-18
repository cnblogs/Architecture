using System.Globalization;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     Base class for implementing <see cref="ICursorPagedCompositionHandler{TComposition,TElement}" />. It wraps an
///     existing pageable query as a cursor paged list: the cursor is the number of underlying items that have been
///     consumed, so callers (e.g. AI models) only need to pass <c>nextCursor</c> back instead of computing page indexes.
///     Items of the underlying pages can be filtered, the next pages are fetched until the limit is satisfied.
///     Paging backwards is supported as well: <c>prevCursor</c> is negative, the underlying pages are then scanned backwards.
/// </summary>
/// <typeparam name="TComposition">The type of composition.</typeparam>
/// <typeparam name="TQuery">The existing pageable query to wrap.</typeparam>
/// <typeparam name="TElement">The type for each item in results.</typeparam>
public abstract class CursorPagedCompositionHandlerBase<TComposition, TQuery, TElement>(ISender sender)
    : ICursorPagedCompositionHandler<TComposition, TElement>
    where TComposition : ICursorPagedComposition<TElement>
    where TQuery : IPageableQuery<TElement>
{
    /// <inheritdoc />
    public async Task<CursorPagedList<TElement>?> Handle(TComposition request, CancellationToken cancellationToken)
    {
        if (request.Limit is not { } limit)
        {
            var all = await SendPageAsync(request, null, cancellationToken);
            var allItems = await FilterAsync(request, all.Items.ToList(), cancellationToken);
            var allTotalCount = await GetTotalCountAsync(request, all, cancellationToken);
            return new CursorPagedList<TElement>(allItems, null, null, allTotalCount);
        }

        if (limit <= 0)
        {
            // the underlying query returns the total count only when its page size is 0
            var count = await SendPageAsync(request, new PagingParams(1, 0), cancellationToken);
            return new CursorPagedList<TElement>([], null, null, await GetTotalCountAsync(request, count, cancellationToken));
        }

        // The cursor is an offset into the underlying items, a negative one pages backwards. An invalid cursor is ignored,
        // the composition starts from the first item.
        var offset = int.TryParse(request.Cursor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
        var items = new List<TElement>(limit);
        string? nextCursor = null;
        string? prevCursor = null;
        PagedList<TElement> page;
        if (offset >= 0)
        {
            var end = offset;
            var firstOffset = 0;
            do
            {
                var pageSize = Math.Max(GetInnerPageSize(limit), 1);
                page = await SendPageAsync(request, new PagingParams(end / pageSize + 1, pageSize), cancellationToken);
                var batchStart = end;
                var pageItems = page.Items.Skip(end % pageSize).ToList();
                if (pageItems.Count == 0)
                {
                    break;
                }

                var kept = await FilterAsync(request, pageItems, cancellationToken);
                EnsureFromPage(pageItems, kept);

                var take = Math.Min(kept.Count, limit - items.Count);
                if (items.Count == 0 && take > 0)
                {
                    firstOffset = batchStart + IndexOfItem(pageItems, kept[0]);
                }

                items.AddRange(kept.Take(take));
                if (take < kept.Count)
                {
                    // some kept items of this page are not returned, the next call resumes from the first one of them.
                    nextCursor = FormatOffset(batchStart + IndexOfItem(pageItems, kept[take]));
                    break;
                }

                end += pageItems.Count;
                if (end >= page.TotalCount || page.Items.Count < pageSize)
                {
                    break;
                }

                if (items.Count >= limit)
                {
                    nextCursor = FormatOffset(end);
                    break;
                }
            }
            while (true);

            // Items before the cursor existed when it was issued, assume they are still there instead of querying again. A
            // page fetched from the first item has nothing before it, whether the filter kept that item or not.
            var previousOffset = items.Count > 0 ? firstOffset : offset;
            prevCursor = offset > 0 ? FormatOffset(-previousOffset) : null;
        }
        else
        {
            // The previous page ends at the cursor: the underlying pages are scanned backwards, the kept items of each page
            // are put before the ones collected so far, until the limit is satisfied or the start is reached.
            var collected = new List<TElement>();
            var end = (int)Math.Min(-(long)offset, int.MaxValue);
            while (true)
            {
                var pageSize = Math.Max(GetInnerPageSize(limit), 1);
                var pageIndex = (end - 1) / pageSize + 1;
                page = await SendPageAsync(request, new PagingParams(pageIndex, pageSize), cancellationToken);
                var pageStart = (pageIndex - 1) * pageSize;
                var pageItems = page.Items.Take(end - pageStart).ToList();
                if (pageItems.Count == 0)
                {
                    // Items were removed since the cursor was issued, continue from the end of the data.
                    end = Math.Min(end, page.TotalCount);
                    if (end == 0)
                    {
                        break;
                    }

                    continue;
                }

                var kept = await FilterAsync(request, pageItems, cancellationToken);
                EnsureFromPage(pageItems, kept);

                var need = limit - collected.Count;
                if (kept.Count >= need)
                {
                    // The last kept items of this page complete the page, the collected ones come after them.
                    var pageKept = kept.Skip(kept.Count - need).ToList();
                    items.AddRange(pageKept);
                    items.AddRange(collected);
                    // Whether items remain before this page is only known for sure when the page starts at offset 0.
                    var hasPrev = kept.Count > need || pageStart > 0;
                    prevCursor = hasPrev ? FormatOffset(-(pageStart + IndexOfItem(pageItems, pageKept[0]))) : null;
                    break;
                }

                collected.InsertRange(0, kept);
                if (pageStart == 0)
                {
                    items.AddRange(collected);
                    break;
                }

                end = pageStart;
            }

            // The page continues where the caller came from, so there is always a way back.
            nextCursor = FormatOffset(-offset);
        }

        return new CursorPagedList<TElement>(items, nextCursor, prevCursor, await GetTotalCountAsync(request, page, cancellationToken));
    }

    /// <summary>
    ///     Create the underlying pageable query. <paramref name="pagingParams" /> is <c>null</c> when no paging is requested,
    ///     and has a page size of <c>0</c> when only the total count is requested.
    /// </summary>
    /// <param name="request">The composition.</param>
    /// <param name="pagingParams">The paging parameters of the underlying query.</param>
    /// <returns>The pageable query.</returns>
    protected abstract TQuery CreatePageQuery(TComposition request, PagingParams? pagingParams);

    /// <summary>
    ///     Filter the items of one page of the underlying query, all items are kept by default. The returned items must come
    ///     from <paramref name="items" />. The total count of the underlying query usually no longer matches the filtered
    ///     result, override <see cref="GetTotalCountAsync" /> to decide what <see cref="CursorPagedList{T}.TotalCount" />
    ///     should be.
    /// </summary>
    /// <param name="request">The composition.</param>
    /// <param name="items">The items of one page of the underlying query.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The items to keep.</returns>
    protected virtual Task<IReadOnlyList<TElement>> FilterAsync(
        TComposition request,
        IReadOnlyList<TElement> items,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(items);
    }

    /// <summary>
    ///     Get the total count of the result, it is called once for each request. It is the total count of the underlying
    ///     query by default, override it to return <c>null</c> when the count is unknown (e.g. items are filtered by
    ///     <see cref="FilterAsync" />), or a count computed from elsewhere.
    /// </summary>
    /// <param name="request">The composition.</param>
    /// <param name="page">The underlying page fetched for this request, it is a count-only page when only the total count is requested.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The total count, or <c>null</c> when it is unknown.</returns>
    protected virtual Task<int?> GetTotalCountAsync(
        TComposition request,
        PagedList<TElement> page,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<int?>(page.TotalCount);
    }

    /// <summary>
    ///     How many items are fetched from the underlying query at a time, it is the limit of the request by default.
    ///     Increase it when <see cref="FilterAsync" /> keeps only a small part of the items, to reduce round trips.
    /// </summary>
    /// <param name="limit">The limit of the request.</param>
    /// <returns>The page size used to fetch the underlying query.</returns>
    protected virtual int GetInnerPageSize(int limit)
    {
        return limit;
    }

    private async Task<PagedList<TElement>> SendPageAsync(
        TComposition request,
        PagingParams? pagingParams,
        CancellationToken cancellationToken)
    {
        var page = await sender.Send(CreatePageQuery(request, pagingParams), cancellationToken);
        return page;
    }

    private static void EnsureFromPage(List<TElement> pageItems, IReadOnlyList<TElement> kept)
    {
        // the resume offset is computed from the positions of items in the page, so the filter must keep the page items.
        foreach (var item in kept)
        {
            IndexOfItem(pageItems, item);
        }
    }

    private static int IndexOfItem(List<TElement> pageItems, TElement item)
    {
        var index = pageItems.FindIndex(x => ReferenceEquals(x, item));
        if (index < 0)
        {
            index = pageItems.IndexOf(item);
        }

        return index >= 0
            ? index
            : throw new InvalidOperationException("The items returned by FilterAsync must come from the page.");
    }

    private static string FormatOffset(int offset)
    {
        return offset.ToString(CultureInfo.InvariantCulture);
    }
}
