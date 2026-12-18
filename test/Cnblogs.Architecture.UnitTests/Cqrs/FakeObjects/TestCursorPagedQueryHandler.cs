using System.Linq.Expressions;
using Cnblogs.Architecture.Ddd.Cqrs.EntityFramework;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;
using Microsoft.EntityFrameworkCore;

namespace Cnblogs.Architecture.UnitTests.Cqrs.FakeObjects;

public class TestCursorPagedQueryHandler(
    DbContext context,
    IReadOnlyList<OrderBySegment> cursorKeys,
    CursorEncoding cursorEncoding = CursorEncoding.Plain,
    Expression<Func<FakePost, bool>>? filter = null)
    : EfCursorPagedQueryHandler<TestCursorPagedQuery, FakePost, FakePostDto>
{
    /// <inheritdoc />
    protected override IReadOnlyList<OrderBySegment> CursorKeys { get; } = cursorKeys;

    /// <inheritdoc />
    protected override CursorEncoding CursorEncoding { get; } = cursorEncoding;

    /// <inheritdoc />
    protected override IQueryable<FakePost> Filter(TestCursorPagedQuery query)
    {
        var queryable = context.Set<FakePost>().AsNoTracking();
        return filter == null ? queryable : queryable.Where(filter);
    }

    public static IReadOnlyList<OrderBySegment>? MapCursorKeysForTest(IReadOnlyList<OrderBySegment> cursorKeys)
    {
        return MapCursorKeysToEntity(cursorKeys);
    }
}
