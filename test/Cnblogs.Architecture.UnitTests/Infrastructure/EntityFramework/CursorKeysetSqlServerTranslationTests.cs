using Cnblogs.Architecture.Ddd.Cqrs.EntityFramework;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.UnitTests.Cqrs.FakeObjects;
using Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;
using Microsoft.EntityFrameworkCore;

namespace Cnblogs.Architecture.UnitTests.Infrastructure.EntityFramework;

public class CursorKeysetSqlServerTranslationTests
{
    // InMemory 提供程序不会校验 SQL 能否翻译，这里用 SQL Server 提供程序生成 SQL；只需要模型，不会真正连接数据库。
    private const string ConnectionString =
        "Server=localhost;Database=unused;User ID=unused;Password=unused;TrustServerCertificate=True";

    private static readonly OrderBySegment DescendingDateAdded =
        OrderBySegment.Create<FakePost, DateTimeOffset>(true, x => x.DateAdded);

    private static readonly OrderBySegment DescendingId = OrderBySegment.Create<FakePost, int>(true, x => x.Id);

    private static readonly OrderBySegment AscendingTitle = OrderBySegment.Create<FakePost, string>(false, x => x.Title);

    private static readonly DateTimeOffset CursorDateAdded = new(2026, 1, 10, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AfterCursor_SingleKey_TranslatesToParameterizedSql()
    {
        // Arrange
        using var context = CreateContext();
        OrderBySegment[] keys = [DescendingId];

        // Act
        var sql = context.Set<FakePost>().AsNoTracking()
            .OrderBy(keys)
            .AfterCursor(keys, [15])
            .Take(21)
            .ToQueryString();

        // Assert
        Assert.Contains("DECLARE @", sql);
        Assert.Contains("WHERE [f].[Id] <", sql);
        Assert.Contains("ORDER BY [f].[Id] DESC", sql);
        Assert.Contains("TOP(@", sql);
        Assert.DoesNotContain("15", SelectPart(sql));
    }

    [Fact]
    public void AfterCursor_CompositeKeys_TranslatesToOrCombinedPredicate()
    {
        // Arrange
        using var context = CreateContext();
        OrderBySegment[] keys = [DescendingDateAdded, DescendingId];

        // Act
        var sql = context.Set<FakePost>().AsNoTracking()
            .OrderBy(keys)
            .AfterCursor(keys, [CursorDateAdded, 15])
            .Take(21)
            .ToQueryString();

        // Assert
        Assert.Contains("WHERE [f].[DateAdded] <", sql);
        Assert.Contains(" OR ([f].[DateAdded] = ", sql);
        Assert.Contains(" AND [f].[Id] <", sql);
        Assert.DoesNotContain("2026-01-10", SelectPart(sql));
    }

    [Fact]
    public void AfterCursor_StringKey_TranslatesToDirectComparison()
    {
        // Arrange — string has no < or > operator, the predicate uses CompareTo, which EF Core translates back to a plain comparison.
        using var context = CreateContext();
        OrderBySegment[] keys = [AscendingTitle];

        // Act
        var sql = context.Set<FakePost>().AsNoTracking()
            .OrderBy(keys)
            .AfterCursor(keys, ["post 3"])
            .Take(21)
            .ToQueryString();

        // Assert
        Assert.Contains("WHERE [f].[Title] >", sql);
        Assert.DoesNotContain("CASE", SelectPart(sql));
        Assert.DoesNotContain("N'post 3'", SelectPart(sql));
    }

    [Fact]
    public void AfterCursor_GuidKey_TranslatesToDirectComparison()
    {
        // Arrange
        using var context = new GuidDbContext(new DbContextOptionsBuilder<GuidDbContext>().UseSqlServer(ConnectionString).Options);
        OrderBySegment[] keys = [OrderBySegment.Create<GuidKeyedEntity, Guid>(true, x => x.Id)];

        // Act
        var sql = context.Entities
            .OrderBy(keys)
            .AfterCursor(keys, [Guid.Empty])
            .Take(21)
            .ToQueryString();

        // Assert
        Assert.Contains("].[Id] <", sql);
    }

    [Fact]
    public void BeforeCursor_SingleKey_TranslatesToParameterizedSql()
    {
        // Arrange — the query is ordered in the opposite direction when walking backwards.
        using var context = CreateContext();
        OrderBySegment[] keys = [DescendingId];
        OrderBySegment[] ascendingKeys = [OrderBySegment.Create<FakePost, int>(false, x => x.Id)];

        // Act
        var sql = context.Set<FakePost>().AsNoTracking()
            .OrderBy(ascendingKeys)
            .BeforeCursor(keys, [15])
            .Take(21)
            .ToQueryString();

        // Assert
        Assert.Contains("DECLARE @", sql);
        Assert.Contains("WHERE [f].[Id] >", sql);
        Assert.Contains("ORDER BY [f].[Id]", sql);
        Assert.DoesNotContain("ORDER BY [f].[Id] DESC", sql);
        Assert.Contains("TOP(@", sql);
        Assert.DoesNotContain("15", SelectPart(sql));
    }

    [Fact]
    public void BeforeCursor_CompositeKeys_TranslatesToOrCombinedPredicate()
    {
        // Arrange
        using var context = CreateContext();
        OrderBySegment[] keys = [DescendingDateAdded, DescendingId];
        OrderBySegment[] ascendingKeys =
        [
            OrderBySegment.Create<FakePost, DateTimeOffset>(false, x => x.DateAdded),
            OrderBySegment.Create<FakePost, int>(false, x => x.Id)
        ];

        // Act
        var sql = context.Set<FakePost>().AsNoTracking()
            .OrderBy(ascendingKeys)
            .BeforeCursor(keys, [CursorDateAdded, 15])
            .Take(21)
            .ToQueryString();

        // Assert
        Assert.Contains("WHERE [f].[DateAdded] >", sql);
        Assert.Contains(" OR ([f].[DateAdded] = ", sql);
        Assert.Contains(" AND [f].[Id] >", sql);
        Assert.DoesNotContain("2026-01-10", SelectPart(sql));
    }

    [Fact]
    public void BeforeCursor_StringKey_TranslatesToDirectComparison()
    {
        // Arrange
        using var context = CreateContext();
        OrderBySegment[] descendingKeys = [OrderBySegment.Create<FakePost, string>(true, x => x.Title)];

        // Act
        var sql = context.Set<FakePost>().AsNoTracking()
            .OrderBy(descendingKeys)
            .BeforeCursor([AscendingTitle], ["post 3"])
            .Take(21)
            .ToQueryString();

        // Assert
        Assert.Contains("WHERE [f].[Title] <", sql);
        Assert.DoesNotContain("CASE", SelectPart(sql));
        Assert.DoesNotContain("N'post 3'", SelectPart(sql));
    }

    [Fact]
    public async Task Handle_PositionalRecordProjection_OrdersAndFiltersOnEntityColumnsAsync()
    {
        // Arrange — Mapster projects FakePostDto (a positional record) through its constructor, which EF Core cannot order by,
        // so the handler must order and filter on the entity columns before projecting. Count and execution are captured,
        // no database is touched.
        using var context = CreateContext();
        var handler = new SqlCapturingHandler(context, [OrderBySegment.Create<FakePostDto, int>(true, x => x.Id)]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(2, "15"), CancellationToken.None);

        // Assert
        var sql = Assert.IsType<string>(handler.Sql);
        Assert.Contains("WHERE [f].[Id] <", sql);
        Assert.Contains("ORDER BY [f].[Id] DESC", sql);
        Assert.Contains("TOP(@", sql);
        Assert.DoesNotContain("15", SelectPart(sql));
        Assert.Equal("2", response.NextCursor);
    }

    [Fact]
    public async Task Handle_PrevCursor_OrdersAndFiltersOnEntityColumnsAsync()
    {
        // Arrange — the previous page walks in the opposite direction: the order is reversed and the predicate keeps the smaller ids.
        using var context = CreateContext();
        var handler = new SqlCapturingHandler(context, [OrderBySegment.Create<FakePostDto, int>(false, x => x.Id)]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(2, "-3"), CancellationToken.None);

        // Assert
        var sql = Assert.IsType<string>(handler.Sql);
        Assert.Contains("WHERE [f].[Id] <", sql);
        Assert.Contains("ORDER BY [f].[Id] DESC", sql);
        Assert.Contains("TOP(@", sql);
        Assert.DoesNotContain("3", SelectPart(sql));
        Assert.Equal([2, 1], response.Items.Select(x => x.Id));
        Assert.Equal("-2", response.PrevCursor);
        Assert.Equal("1", response.NextCursor);
    }

    [Fact]
    public async Task Handle_CompositeKeys_OrdersAndFiltersOnEntityColumnsAsync()
    {
        // Arrange
        using var context = CreateContext();
        OrderBySegment[] keys =
        [
            OrderBySegment.Create<FakePostDto, DateTimeOffset>(true, x => x.DateAdded),
            OrderBySegment.Create<FakePostDto, int>(true, x => x.Id)
        ];
        var handler = new SqlCapturingHandler(context, keys, CursorEncoding.Base64);
        var cursor = CursorEncoder.Encode(
            CursorEncoding.Base64,
            keys,
            [new DateTimeOffset(2026, 1, 10, 8, 0, 0, TimeSpan.Zero), 4]);

        // Act
        await handler.Handle(new TestCursorPagedQuery(2, cursor), CancellationToken.None);

        // Assert
        var sql = Assert.IsType<string>(handler.Sql);
        Assert.Contains("WHERE [f].[DateAdded] <", sql);
        Assert.Contains(" OR ([f].[DateAdded] = ", sql);
        Assert.Contains(" AND [f].[Id] <", sql);
        Assert.Contains("ORDER BY [f].[DateAdded] DESC, [f].[Id] DESC", sql);
        Assert.DoesNotContain("2026-01-10", SelectPart(sql));
    }

    private static FakeDbContext CreateContext()
    {
        return new FakeDbContext(new DbContextOptionsBuilder<FakeDbContext>().UseSqlServer(ConnectionString).Options);
    }

    // DECLARE 语句里会带有参数值的字面量，所以只检查 SELECT 部分。
    private static string SelectPart(string sql)
    {
        return sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];
    }

    private sealed class GuidKeyedEntity
    {
        public Guid Id { get; set; }
    }

    private sealed class GuidDbContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<GuidKeyedEntity> Entities => Set<GuidKeyedEntity>();
    }

    /// <summary>Captures the SQL of the page query instead of executing it, so the handler pipeline can run without a database.</summary>
    private sealed class SqlCapturingHandler(
        DbContext context,
        IReadOnlyList<OrderBySegment> cursorKeys,
        CursorEncoding cursorEncoding = CursorEncoding.Plain)
        : EfCursorPagedQueryHandler<TestCursorPagedQuery, FakePost, FakePostDto>
    {
        public string? Sql { get; private set; }

        /// <inheritdoc />
        protected override IReadOnlyList<OrderBySegment> CursorKeys { get; } = cursorKeys;

        /// <inheritdoc />
        protected override CursorEncoding CursorEncoding { get; } = cursorEncoding;

        /// <inheritdoc />
        protected override Task<int> CountAsync(TestCursorPagedQuery query, IQueryable<FakePost> queryable)
        {
            return Task.FromResult(3);
        }

        /// <inheritdoc />
        protected override IQueryable<FakePost> Filter(TestCursorPagedQuery query)
        {
            return context.Set<FakePost>().AsNoTracking();
        }

        /// <inheritdoc />
        protected override Task<List<FakePostDto>> ToListAsync(
            TestCursorPagedQuery query,
            IQueryable<FakePostDto> queryable)
        {
            Sql = queryable.ToQueryString();
            var time = DateTimeOffset.UnixEpoch;
            return Task.FromResult(new List<FakePostDto> { new(1, time, time), new(2, time, time), new(3, time, time) });
        }
    }
}
