using System.Linq.Expressions;
using System.Reflection;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Mapster;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     Base class for implementing <see cref="ICursorPagedQueryHandler{TQuery,TView}" />. Callers page forward by passing
///     <c>nextCursor</c> back as the cursor, and backwards by passing <c>prevCursor</c> back, so a single cursor parameter
///     covers both directions.
/// </summary>
/// <typeparam name="TQuery">The type of query.</typeparam>
/// <typeparam name="TEntity">The type of entity to query.</typeparam>
/// <typeparam name="TView">The type of projected view model, cursor keys are properties on it.</typeparam>
public abstract class CursorPagedQueryHandlerBase<TQuery, TEntity, TView> : ICursorPagedQueryHandler<TQuery, TView>
    where TQuery : ICursorPagedQuery<TView>
{
    /// <inheritdoc />
    public async Task<CursorPagedList<TView>> Handle(TQuery request, CancellationToken cancellationToken)
    {
        var cursorKeys = CursorKeys;
        var cursorEncoding = CursorEncoding;
        if (cursorKeys.Count == 0)
        {
            throw new InvalidOperationException("Cursor keys cannot be empty.");
        }

        if (cursorEncoding == CursorEncoding.Plain && cursorKeys.Count > 1)
        {
            throw new InvalidOperationException(
                "Plain cursor encoding supports only one cursor key, use Base64 cursor encoding for multiple cursor keys.");
        }

        var queryable = await FilterAsync(request);
        if (request.Limit is not { } limit)
        {
            var items = await ToListAsync(request, CreateOrderedViews(request, queryable, cursorKeys, null, false));
            return new CursorPagedList<TView>(items, null, null, items.Count);
        }

        var totalCount = await CountAsync(request, queryable);
        if (limit <= 0 || totalCount == 0)
        {
            // need count only or no available item, short circuit here.
            return new CursorPagedList<TView>([], null, null, totalCount);
        }

        // an invalid cursor is ignored, the query starts from the first page.
        var hasCursor = CursorEncoder.TryDecode(
            cursorEncoding,
            request.Cursor,
            cursorKeys,
            out var cursorValues,
            out var isPrevious);
        var page = await ToListAsync(
            request,
            CreateOrderedViews(request, queryable, cursorKeys, hasCursor ? cursorValues : null, isPrevious)
                .Take(limit == int.MaxValue ? limit : limit + 1)); // fetch one more item to know whether there is another page in this direction.

        string? nextCursor;
        string? prevCursor;
        if (isPrevious)
        {
            // The items come in reverse order: the extra one tells that a previous page exists, the rest are returned in
            // the original order.
            var hasPrev = page.Count > limit;
            if (hasPrev)
            {
                page.RemoveAt(limit);
            }

            page.Reverse();
            prevCursor = hasPrev ? CreatePrevCursor(page, 0, cursorValues!) : null;

            // The items after the page are where the caller came from, so there is always a way back: when the page is
            // empty the negative index makes the cursor point at that position.
            nextCursor = CreateNextCursor(page, page.Count - 1, cursorValues!);
        }
        else
        {
            var hasNext = page.Count > limit;
            if (hasNext)
            {
                page.RemoveAt(limit);
            }

            nextCursor = hasNext ? CreateNextCursor(page, page.Count - 1, cursorValues!) : null;

            // The cursor was issued when items before it existed, assume they are still there instead of querying again.
            // When the page is empty the negative index makes the cursor point at that position.
            prevCursor = hasCursor ? CreatePrevCursor(page, page.Count > 0 ? 0 : -1, cursorValues!) : null;
        }

        return new CursorPagedList<TView>(page, nextCursor, prevCursor, totalCount);
    }

    /// <summary>
    ///     The cursor keys, they decide the order of items and the content of cursor. They are properties on
    ///     <typeparamref name="TView" /> that have a property with the same name and type on <typeparamref name="TEntity" />,
    ///     and the last one must identify an item uniquely (e.g. the id).
    /// </summary>
    protected abstract IReadOnlyList<OrderBySegment> CursorKeys { get; }

    /// <summary>
    ///     The encoding of cursor. <see cref="CursorEncoding.Plain" /> by default, which supports only one cursor key.
    /// </summary>
    protected virtual CursorEncoding CursorEncoding => CursorEncoding.Plain;

    /// <summary>
    ///     Query for total count.
    /// </summary>
    /// <param name="query">The query parameters.</param>
    /// <param name="queryable">Filtered <see cref="IQueryable{T}" />.</param>
    /// <returns>The total count of items.</returns>
    protected abstract Task<int> CountAsync(TQuery query, IQueryable<TEntity> queryable);

    /// <summary>
    ///     Create queryable and apply filter, return filtered <see cref="IQueryable{T}" />.
    /// </summary>
    /// <param name="query">The query parameter.</param>
    /// <returns>Filtered <see cref="IQueryable{T}" />.</returns>
    protected abstract IQueryable<TEntity> Filter(TQuery query);

    /// <summary>
    ///     Create queryable and apply filter asynchronously, return filtered <see cref="IQueryable{T}" />.
    /// </summary>
    /// <param name="query">The query parameter.</param>
    /// <returns>Filtered <see cref="IQueryable{T}" />.</returns>
    protected virtual Task<IQueryable<TEntity>> FilterAsync(TQuery query)
    {
        return Task.FromResult(Filter(query));
    }

    /// <summary>
    ///     Project item to view model, return projected <see cref="IQueryable{TView}" />.
    /// </summary>
    /// <param name="query">The query parameter.</param>
    /// <param name="queryable">Filtered and ordered <see cref="IQueryable{TEntity}" />, it is ordered by cursor keys only when
    ///     all cursor keys are mapped to <typeparamref name="TEntity" /> by <see cref="MapCursorKeysToEntity" />.
    /// </param>
    /// <returns>Projected <see cref="IQueryable" />.</returns>
    protected virtual IQueryable<TView> ProjectToView(TQuery query, IQueryable<TEntity> queryable)
    {
        return queryable.ProjectToType<TView>();
    }

    /// <summary>
    ///     Execute query and projections, get the actual results.
    /// </summary>
    /// <param name="query">The query parameter.</param>
    /// <param name="queryable">Projected <see cref="IQueryable{TView}" />.</param>
    /// <returns>The query result.</returns>
    protected abstract Task<List<TView>> ToListAsync(TQuery query, IQueryable<TView> queryable);

    /// <summary>
    ///     Map cursor keys on <typeparamref name="TView" /> to the properties with the same name and type on
    ///     <typeparamref name="TEntity" />, so that ordering and cursor filtering can happen before projection, which keeps
    ///     the query translatable by the data provider.
    /// </summary>
    /// <param name="cursorKeys">The cursor keys.</param>
    /// <returns>The mapped cursor keys, or <c>null</c> when any cursor key has no matching property on <typeparamref name="TEntity" />.</returns>
    protected static IReadOnlyList<OrderBySegment>? MapCursorKeysToEntity(IReadOnlyList<OrderBySegment> cursorKeys)
    {
        var entityKeys = new List<OrderBySegment>(cursorKeys.Count);
        foreach (var (isDesc, keyExpression) in cursorKeys)
        {
            if (keyExpression.Body is not MemberExpression { Expression: ParameterExpression } memberAccess)
            {
                return null;
            }

            // 游标键要能对应到实体的同名属性，才能在投影前排序和过滤。
            var property = typeof(TEntity).GetProperty(memberAccess.Member.Name, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || property.CanRead == false || property.PropertyType != memberAccess.Type)
            {
                return null;
            }

            var parameter = Expression.Parameter(typeof(TEntity), "x");
            entityKeys.Add(new OrderBySegment(isDesc, Expression.Lambda(Expression.Property(parameter, property), parameter)));
        }

        return entityKeys;
    }

    // 上一页是截止到游标的那一页：按相反的方向取数，之后再反转顺序。
    private static IReadOnlyList<OrderBySegment> Reverse(IReadOnlyList<OrderBySegment> cursorKeys)
    {
        return cursorKeys.Select(key => key with { IsDesc = !key.IsDesc }).ToList();
    }

    private IQueryable<TView> CreateOrderedViews(
        TQuery request,
        IQueryable<TEntity> queryable,
        IReadOnlyList<OrderBySegment> cursorKeys,
        IReadOnlyList<object?>? cursorValues,
        bool isPrevious)
    {
        var entityCursorKeys = MapCursorKeysToEntity(cursorKeys);
        if (entityCursorKeys == null)
        {
            var views = ProjectToView(request, queryable).OrderBy(isPrevious ? Reverse(cursorKeys) : cursorKeys);
            return Seek(views, cursorKeys, cursorValues, isPrevious);
        }

        var ordered = queryable.OrderBy(isPrevious ? Reverse(entityCursorKeys) : entityCursorKeys);
        return ProjectToView(request, Seek(ordered, entityCursorKeys, cursorValues, isPrevious));
    }

    private static IQueryable<T> Seek<T>(
        IQueryable<T> queryable,
        IReadOnlyList<OrderBySegment> cursorKeys,
        IReadOnlyList<object?>? cursorValues,
        bool isPrevious)
    {
        if (cursorValues == null)
        {
            return queryable;
        }

        return isPrevious ? queryable.BeforeCursor(cursorKeys, cursorValues) : queryable.AfterCursor(cursorKeys, cursorValues);
    }

    private string CreateNextCursor(List<TView> page, int index, IReadOnlyList<object?> cursorValues)
    {
        return CursorEncoder.Encode(CursorEncoding, CursorKeys, GetCursorValues(page, index, cursorValues));
    }

    private string CreatePrevCursor(List<TView> page, int index, IReadOnlyList<object?> cursorValues)
    {
        return CursorEncoder.EncodePrevious(CursorEncoding, CursorKeys, GetCursorValues(page, index, cursorValues));
    }

    private IReadOnlyList<object?> GetCursorValues(List<TView> page, int index, IReadOnlyList<object?> cursorValues)
    {
        if (index < 0)
        {
            return cursorValues;
        }

        // cursor keys are usually first-level properties of the view, read them by reflection to avoid compiling expressions.
        return CursorKeys.Select(key => GetCursorValue(key, page[index])).ToList();
    }

    private static object? GetCursorValue(OrderBySegment key, TView item)
    {
        if (key.PropertyExpression.Body is MemberExpression { Expression: ParameterExpression } memberAccess)
        {
            return memberAccess.Member is PropertyInfo property
                ? property.GetValue(item)
                : ((FieldInfo)memberAccess.Member).GetValue(item);
        }

        var getter = Expression.Lambda<Func<TView, object?>>(
            Expression.Convert(key.PropertyExpression.Body, typeof(object)),
            key.PropertyExpression.Parameters).Compile();
        return getter(item);
    }
}
