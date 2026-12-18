using System.Linq.Expressions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Infrastructure;

public class QueryPagerTests
{
    private record Row(int A, string B, int? N);

    private record GuidRow(Guid Key);

    // 既没有比较运算符，也没有 CompareTo 的类型。
    private sealed class NoComparison(int value)
    {
        public int Value { get; } = value;
    }

    private static readonly OrderBySegment AscendingA = OrderBySegment.Create<Row, int>(false, x => x.A);

    private static readonly OrderBySegment DescendingA = OrderBySegment.Create<Row, int>(true, x => x.A);

    private static readonly OrderBySegment AscendingB = OrderBySegment.Create<Row, string>(false, x => x.B);

    private static readonly OrderBySegment DescendingB = OrderBySegment.Create<Row, string>(true, x => x.B);

    private static readonly OrderBySegment AscendingNullableN = OrderBySegment.Create<Row, int?>(false, x => x.N);

    [Fact]
    public void AfterCursor_AscendingKey_ReturnsGreaterItems()
    {
        // Arrange
        List<Row> rows = [new(1, "a", null), new(2, "a", null), new(3, "a", null), new(4, "a", null), new(5, "a", null)];

        // Act
        var result = rows.AsQueryable().AfterCursor([AscendingA], [2]).ToList();

        // Assert
        Assert.Equal([3, 4, 5], result.Select(x => x.A));
    }

    [Fact]
    public void AfterCursor_DescendingKey_ReturnsLesserItems()
    {
        // Arrange
        List<Row> rows = [new(1, "a", null), new(2, "a", null), new(3, "a", null), new(4, "a", null), new(5, "a", null)];

        // Act
        var result = rows.AsQueryable().OrderBy([DescendingA]).AfterCursor([DescendingA], [3]).ToList();

        // Assert
        Assert.Equal([2, 1], result.Select(x => x.A));
    }

    [Fact]
    public void AfterCursor_StringKey_ReturnsGreaterItems()
    {
        // Arrange
        List<Row> rows = [new(1, "a", null), new(2, "b", null), new(3, "c", null), new(4, "d", null)];

        // Act
        var result = rows.AsQueryable().AfterCursor([AscendingB], ["b"]).ToList();

        // Assert
        Assert.Equal(["c", "d"], result.Select(x => x.B));
    }

    [Fact]
    public void AfterCursor_CompositeKeys_TiesOnFirstKeyResolvedBySecondKey()
    {
        // Arrange
        List<Row> rows =
        [
            new(1, "a", null), new(1, "b", null), new(1, "c", null),
            new(2, "a", null), new(2, "b", null), new(3, "a", null)
        ];
        OrderBySegment[] keys = [DescendingA, DescendingB];

        // Act
        var result = rows.AsQueryable().OrderBy(keys).AfterCursor(keys, [2, "b"]).ToList();

        // Assert
        Assert.Equal([(2, "a"), (1, "c"), (1, "b"), (1, "a")], result.Select(x => (x.A, x.B)));
    }

    [Fact]
    public void AfterCursor_NullableKey_ReturnsGreaterItemsOnly()
    {
        // Arrange
        List<Row> rows = [new(1, "a", null), new(2, "a", 1), new(3, "a", 3), new(4, "a", 5)];

        // Act
        var result = rows.AsQueryable().AfterCursor([AscendingNullableN], [1]).ToList();

        // Assert
        Assert.Equal([3, 4], result.Select(x => x.A));
    }

    [Fact]
    public void AfterCursor_GuidKey_ReturnsGreaterItems()
    {
        // Arrange
        var low = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var middle = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var high = Guid.Parse("00000000-0000-0000-0000-000000000003");
        List<GuidRow> rows = [new(low), new(middle), new(high)];
        var key = OrderBySegment.Create<GuidRow, Guid>(false, x => x.Key);

        // Act
        var result = rows.AsQueryable().AfterCursor([key], [middle]).ToList();

        // Assert
        Assert.Equal([high], result.Select(x => x.Key));
    }

    [Fact]
    public void AfterCursor_ValuesCountMismatch_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().AfterCursor([AscendingA], [1, 2]).ToList());
    }

    [Fact]
    public void AfterCursor_EmptyKeys_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().AfterCursor([], []).ToList());
    }

    [Fact]
    public void AfterCursor_NullValue_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().AfterCursor([AscendingA], [null]).ToList());
    }

    [Fact]
    public void AfterCursor_ValueTypeMismatch_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().AfterCursor([AscendingA], [1L]).ToList());
    }

    [Fact]
    public void AfterCursor_TypeWithoutOperators_ThrowsInvalidOperationException()
    {
        // Arrange
        var key = new OrderBySegment(
            false,
            (Expression<Func<NoComparison, NoComparison>>)(x => x));

        // Act
        var action = () => new List<NoComparison>().AsQueryable().AfterCursor([key], [new NoComparison(1)]).ToList();

        // Assert
        Assert.Throws<InvalidOperationException>(action);
    }

    [Fact]
    public void AfterCursor_CursorValuesAreNotInlinedAsConstants()
    {
        // Arrange — cursor values are shaped like closure member accesses so EF Core turns them into SQL parameters.
        IQueryable<Row> queryable = new List<Row>().AsQueryable().AfterCursor([AscendingA], [15]);
        var constants = new List<object?>();

        // Act
        new ConstantCollector(constants).Visit(queryable.Expression);

        // Assert
        Assert.DoesNotContain(constants, constant => constant is int);
        Assert.Contains(constants, constant => constant?.GetType().GetProperty("Value") != null);
    }

    [Fact]
    public void BeforeCursor_AscendingKey_ReturnsLesserItemsInReverseOrder()
    {
        // Arrange — going backwards the query is ordered in the opposite direction.
        List<Row> rows = [new(1, "a", null), new(2, "a", null), new(3, "a", null), new(4, "a", null), new(5, "a", null)];

        // Act
        var result = rows.AsQueryable().OrderBy([DescendingA]).BeforeCursor([AscendingA], [3]).ToList();

        // Assert
        Assert.Equal([2, 1], result.Select(x => x.A));
    }

    [Fact]
    public void BeforeCursor_DescendingKey_ReturnsGreaterItemsInAscendingOrder()
    {
        // Arrange
        List<Row> rows = [new(1, "a", null), new(2, "a", null), new(3, "a", null), new(4, "a", null), new(5, "a", null)];

        // Act
        var result = rows.AsQueryable().OrderBy([AscendingA]).BeforeCursor([DescendingA], [3]).ToList();

        // Assert
        Assert.Equal([4, 5], result.Select(x => x.A));
    }

    [Fact]
    public void BeforeCursor_StringKey_ReturnsLesserItems()
    {
        // Arrange
        List<Row> rows = [new(1, "a", null), new(2, "b", null), new(3, "c", null), new(4, "d", null)];

        // Act
        var result = rows.AsQueryable().OrderBy([DescendingB]).BeforeCursor([AscendingB], ["b"]).ToList();

        // Assert
        Assert.Equal(["a"], result.Select(x => x.B));
    }

    [Fact]
    public void BeforeCursor_CompositeKeys_TiesOnFirstKeyResolvedBySecondKey()
    {
        // Arrange
        List<Row> rows =
        [
            new(1, "a", null), new(1, "b", null), new(1, "c", null),
            new(2, "a", null), new(2, "b", null), new(3, "a", null)
        ];
        OrderBySegment[] keys = [DescendingA, DescendingB];
        OrderBySegment[] ascendingKeys = [AscendingA, AscendingB];

        // Act
        var result = rows.AsQueryable().OrderBy(ascendingKeys).BeforeCursor(keys, [2, "b"]).ToList();

        // Assert — only (3, "a") precedes (2, "b") in descending order, whatever follows (2, "b") on the second key.
        Assert.Equal([(3, "a")], result.Select(x => (x.A, x.B)));
    }

    [Fact]
    public void BeforeCursor_NullableKey_ReturnsLesserItemsOnly()
    {
        // Arrange
        List<Row> rows = [new(1, "a", null), new(2, "a", 1), new(3, "a", 3), new(4, "a", 5)];

        // Act
        var result = rows.AsQueryable().OrderBy([DescendingA]).BeforeCursor([AscendingNullableN], [3]).ToList();

        // Assert
        Assert.Equal([2], result.Select(x => x.A));
    }

    [Fact]
    public void BeforeCursor_GuidKey_ReturnsLesserItems()
    {
        // Arrange
        var low = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var middle = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var high = Guid.Parse("00000000-0000-0000-0000-000000000003");
        List<GuidRow> rows = [new(low), new(middle), new(high)];
        var key = OrderBySegment.Create<GuidRow, Guid>(false, x => x.Key);

        // Act
        var result = rows.AsQueryable().BeforeCursor([key], [middle]).ToList();

        // Assert
        Assert.Equal([low], result.Select(x => x.Key));
    }

    [Fact]
    public void BeforeCursor_ValuesCountMismatch_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().BeforeCursor([AscendingA], [1, 2]).ToList());
    }

    [Fact]
    public void BeforeCursor_EmptyKeys_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().BeforeCursor([], []).ToList());
    }

    [Fact]
    public void BeforeCursor_NullValue_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().BeforeCursor([AscendingA], [null]).ToList());
    }

    [Fact]
    public void BeforeCursor_ValueTypeMismatch_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new List<Row>().AsQueryable().BeforeCursor([AscendingA], [1L]).ToList());
    }

    [Fact]
    public void BeforeCursor_TypeWithoutOperators_ThrowsInvalidOperationException()
    {
        // Arrange
        var key = new OrderBySegment(
            false,
            (Expression<Func<NoComparison, NoComparison>>)(x => x));

        // Act
        var action = () => new List<NoComparison>().AsQueryable().BeforeCursor([key], [new NoComparison(1)]).ToList();

        // Assert
        Assert.Throws<InvalidOperationException>(action);
    }

    [Fact]
    public void BeforeCursor_CursorValuesAreNotInlinedAsConstants()
    {
        // Arrange — cursor values are shaped like closure member accesses so EF Core turns them into SQL parameters.
        IQueryable<Row> queryable = new List<Row>().AsQueryable().BeforeCursor([AscendingA], [15]);
        var constants = new List<object?>();

        // Act
        new ConstantCollector(constants).Visit(queryable.Expression);

        // Assert
        Assert.DoesNotContain(constants, constant => constant is int);
        Assert.Contains(constants, constant => constant?.GetType().GetProperty("Value") != null);
    }

    private sealed class ConstantCollector(List<object?> constants) : ExpressionVisitor
    {
        protected override Expression VisitConstant(ConstantExpression node)
        {
            constants.Add(node.Value);
            return base.VisitConstant(node);
        }
    }
}
