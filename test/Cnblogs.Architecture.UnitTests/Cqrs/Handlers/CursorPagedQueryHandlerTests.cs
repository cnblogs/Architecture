using System.Linq.Expressions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.UnitTests.Cqrs.FakeObjects;
using Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;
using Microsoft.EntityFrameworkCore;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Handlers;

public class CursorPagedQueryHandlerTests
{
    private static readonly OrderBySegment AscendingId = OrderBySegment.Create<FakePostDto, int>(false, x => x.Id);

    private static readonly OrderBySegment DescendingId = OrderBySegment.Create<FakePostDto, int>(true, x => x.Id);

    private static readonly OrderBySegment DescendingDateAdded =
        OrderBySegment.Create<FakePostDto, DateTimeOffset>(true, x => x.DateAdded);

    [Fact]
    public async Task Handle_NoLimit_AllItemsAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(), CancellationToken.None);

        // Assert
        Assert.Equal(posts.Count, response.TotalCount);
        Assert.Equal(posts.Select(x => x.Id), response.Items.Select(x => x.Id));
        Assert.Null(response.NextCursor);
        Assert.False(response.HasNext);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Handle_ZeroOrNegativeLimit_CountOnlyAsync(int limit)
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(limit), CancellationToken.None);

        // Assert
        Assert.Equal(posts.Count, response.TotalCount);
        Assert.Empty(response.Items);
        Assert.Null(response.NextCursor);
        Assert.Null(response.PrevCursor);
    }

    [Fact]
    public async Task Handle_FirstPage_LimitItemsAndNextCursorWithoutPrevCursorAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(3), CancellationToken.None);

        // Assert — the first page has no previous page.
        Assert.Equal(posts.Count, response.TotalCount);
        Assert.Equal([1, 2, 3], response.Items.Select(x => x.Id));
        Assert.Equal("3", response.NextCursor);
        Assert.True(response.HasNext);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
    }

    [Fact]
    public async Task Handle_FollowNextCursors_WalksAllItemsAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);
        var ids = new List<int>();
        string? cursor = null;

        // Act
        do
        {
            var response = await handler.Handle(new TestCursorPagedQuery(2, cursor), CancellationToken.None);
            Assert.Equal(posts.Count, response.TotalCount);
            ids.AddRange(response.Items.Select(x => x.Id));
            cursor = response.NextCursor;
        }
        while (cursor != null);

        // Assert
        Assert.Equal(posts.Select(x => x.Id), ids);
    }

    [Fact]
    public async Task Handle_LastPage_NextCursorIsNullAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);
        var firstPage = await handler.Handle(new TestCursorPagedQuery(5), CancellationToken.None);

        // Act
        var lastPage = await handler.Handle(new TestCursorPagedQuery(5, firstPage.NextCursor), CancellationToken.None);

        // Assert
        Assert.Equal([6, 7], lastPage.Items.Select(x => x.Id));
        Assert.Null(lastPage.NextCursor);
        Assert.False(lastPage.HasNext);
        Assert.Equal("-6", lastPage.PrevCursor);
        Assert.True(lastPage.HasPrev);
        Assert.Equal(posts.Count, lastPage.TotalCount);
    }

    [Fact]
    public async Task Handle_ExactLimit_NextCursorIsNullAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(posts.Count), CancellationToken.None);

        // Assert
        Assert.Equal(posts.Select(x => x.Id), response.Items.Select(x => x.Id));
        Assert.Null(response.NextCursor);
        Assert.False(response.HasNext);
    }

    [Theory]
    [InlineData("not a number")]
    [InlineData("-not a number")]
    public async Task Handle_InvalidCursor_StartsFromFirstPageAsync(string cursor)
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(3, cursor), CancellationToken.None);

        // Assert — an invalid cursor is ignored, whichever direction it claims.
        Assert.Equal([1, 2, 3], response.Items.Select(x => x.Id));
        Assert.Equal("3", response.NextCursor);
        Assert.Null(response.PrevCursor);
    }

    [Fact]
    public async Task Handle_PrevCursor_ReturnsPreviousPageAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);
        var secondPage = await handler.Handle(new TestCursorPagedQuery(3, "3"), CancellationToken.None);

        // Act
        var firstPage = await handler.Handle(new TestCursorPagedQuery(3, secondPage.PrevCursor), CancellationToken.None);

        // Assert — the previous cursor of the second page leads back to the first one.
        Assert.Equal([4, 5, 6], secondPage.Items.Select(x => x.Id));
        Assert.Equal("-4", secondPage.PrevCursor);
        Assert.True(secondPage.HasPrev);
        Assert.Equal([1, 2, 3], firstPage.Items.Select(x => x.Id));
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("3", firstPage.NextCursor);
        Assert.True(firstPage.HasNext);
        Assert.Equal(posts.Count, firstPage.TotalCount);
    }

    [Fact]
    public async Task Handle_FollowPrevCursors_WalksBackToFirstPageAsync()
    {
        // Arrange — walk to the end first, then follow the previous cursors back to the beginning.
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);
        string? cursor = null;
        CursorPagedList<FakePostDto> lastPage;
        do
        {
            lastPage = await handler.Handle(new TestCursorPagedQuery(3, cursor), CancellationToken.None);
            cursor = lastPage.NextCursor;
        }
        while (cursor != null);

        // Act
        var ids = new List<int>();
        cursor = lastPage.PrevCursor;
        while (cursor != null)
        {
            var page = await handler.Handle(new TestCursorPagedQuery(3, cursor), CancellationToken.None);
            ids.AddRange(page.Items.Select(x => x.Id));
            cursor = page.PrevCursor;
        }

        // Assert — the last page holds one item, the pages before it come back in their original order.
        Assert.Equal([7], lastPage.Items.Select(x => x.Id));
        Assert.Equal([4, 5, 6, 1, 2, 3], ids);
    }

    [Fact]
    public async Task Handle_DescendingKey_PrevCursor_ReturnsItemsBeforeCursorInDescendingOrderAsync()
    {
        // Arrange — in descending order the items before [3, 2, 1] are the greater ids.
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [DescendingId]);
        var lastPage = await handler.Handle(new TestCursorPagedQuery(3, "4"), CancellationToken.None);

        // Act
        var middlePage = await handler.Handle(new TestCursorPagedQuery(3, lastPage.PrevCursor), CancellationToken.None);
        var firstPage = await handler.Handle(new TestCursorPagedQuery(3, middlePage.PrevCursor), CancellationToken.None);

        // Assert
        Assert.Equal([3, 2, 1], lastPage.Items.Select(x => x.Id));
        Assert.Equal("-3", lastPage.PrevCursor);
        Assert.Equal([6, 5, 4], middlePage.Items.Select(x => x.Id));
        Assert.Equal("-6", middlePage.PrevCursor);
        Assert.Equal("4", middlePage.NextCursor);
        Assert.Equal([7], firstPage.Items.Select(x => x.Id));
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("7", firstPage.NextCursor);
    }

    [Fact]
    public async Task Handle_PrevCursorAtFirstItem_EmptyPageWithNextCursorAsync()
    {
        // Arrange — there is nothing before the first item.
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(3, "-1"), CancellationToken.None);

        // Assert — the empty page still tells the way back to where the caller came from.
        Assert.Empty(response.Items);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
        Assert.Equal("1", response.NextCursor);
        Assert.True(response.HasNext);
    }

    [Fact]
    public async Task Handle_NextCursorAfterLastItem_EmptyPageWithPrevCursorAsync()
    {
        // Arrange — the items after the cursor were removed since it was issued.
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId]);

        // Act
        var response = await handler.Handle(new TestCursorPagedQuery(3, "7"), CancellationToken.None);

        // Assert — the empty page still tells the way back to where the caller came from.
        Assert.Empty(response.Items);
        Assert.Null(response.NextCursor);
        Assert.False(response.HasNext);
        Assert.Equal("-7", response.PrevCursor);
        Assert.True(response.HasPrev);
    }

    [Fact]
    public async Task Handle_BackwardFiltered_OnlyMatchingItemsAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId], filter: x => x.Id % 2 == 0);
        var lastPage = await handler.Handle(new TestCursorPagedQuery(2, "4"), CancellationToken.None);

        // Act
        var firstPage = await handler.Handle(new TestCursorPagedQuery(2, lastPage.PrevCursor), CancellationToken.None);

        // Assert — the filtered items before 6 are 2 and 4, not 5.
        Assert.Equal([6], lastPage.Items.Select(x => x.Id));
        Assert.Equal("-6", lastPage.PrevCursor);
        Assert.Equal([2, 4], firstPage.Items.Select(x => x.Id));
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("4", firstPage.NextCursor);
    }

    [Fact]
    public async Task Handle_DescendingKey_FollowNextCursors_WalksInDescendingOrderAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [DescendingId]);
        var ids = new List<int>();
        string? cursor = null;

        // Act
        do
        {
            var response = await handler.Handle(new TestCursorPagedQuery(3, cursor), CancellationToken.None);
            ids.AddRange(response.Items.Select(x => x.Id));
            cursor = response.NextCursor;
        }
        while (cursor != null);

        // Assert
        Assert.Equal(posts.Select(x => x.Id).OrderByDescending(x => x), ids);
    }

    [Fact]
    public async Task Handle_Base64EncodingWithCompositeKeys_FollowNextCursors_WalksAllItemsAsync()
    {
        // Arrange — three posts share the same DateAdded, the Id key breaks the tie.
        var posts = CreatePosts();
        OrderBySegment[] keys = [DescendingDateAdded, DescendingId];
        var handler = await CreateHandlerAsync(posts, keys, CursorEncoding.Base64);
        var ids = new List<int>();
        string? cursor = null;
        string? firstCursor = null;

        // Act
        do
        {
            var response = await handler.Handle(new TestCursorPagedQuery(2, cursor), CancellationToken.None);
            ids.AddRange(response.Items.Select(x => x.Id));
            cursor = response.NextCursor;
            firstCursor ??= cursor;
        }
        while (cursor != null);

        // Assert
        Assert.Equal([3, 2, 1, 5, 4, 7, 6], ids);
        Assert.False(int.TryParse(firstCursor, out _));
    }

    [Fact]
    public async Task Handle_Base64EncodingWithCompositeKeys_FollowPrevCursors_WalksBackToFirstPageAsync()
    {
        // Arrange — walk to the end first, then follow the previous cursors back to the beginning.
        var posts = CreatePosts();
        OrderBySegment[] keys = [DescendingDateAdded, DescendingId];
        var handler = await CreateHandlerAsync(posts, keys, CursorEncoding.Base64);
        string? cursor = null;
        CursorPagedList<FakePostDto> lastPage;
        do
        {
            lastPage = await handler.Handle(new TestCursorPagedQuery(2, cursor), CancellationToken.None);
            cursor = lastPage.NextCursor;
        }
        while (cursor != null);

        // Act
        var ids = new List<int>();
        cursor = lastPage.PrevCursor;
        while (cursor != null)
        {
            Assert.StartsWith("-", cursor);
            var page = await handler.Handle(new TestCursorPagedQuery(2, cursor), CancellationToken.None);
            ids.AddRange(page.Items.Select(x => x.Id));
            cursor = page.PrevCursor;
        }

        // Assert — the forward pages are [3, 2], [1, 5], [4, 7] and [6], so the pages before the last one come back in
        // reverse page order, each in its original order.
        Assert.Equal([6], lastPage.Items.Select(x => x.Id));
        Assert.Equal([4, 7, 1, 5, 3, 2], ids);
    }

    [Fact]
    public async Task Handle_Base64EncodingWithChangedKeys_InvalidCursorIgnoredAsync()
    {
        // Arrange — a cursor issued for other keys must not be applied.
        var posts = CreatePosts();
        var idHandler = await CreateHandlerAsync(posts, [DescendingId], CursorEncoding.Base64);
        var firstPage = await idHandler.Handle(new TestCursorPagedQuery(2), CancellationToken.None);
        var dateHandler = await CreateHandlerAsync(posts, [DescendingDateAdded, DescendingId], CursorEncoding.Base64);

        // Act
        var response = await dateHandler.Handle(new TestCursorPagedQuery(2, firstPage.NextCursor), CancellationToken.None);

        // Assert
        Assert.Equal([3, 2], response.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task Handle_NegativeKeyValues_CursorsRoundTripAsync()
    {
        // Arrange — a negative value would look like a previous-page cursor, so the encoder escapes it.
        var today = new DateTimeOffset(2026, 1, 10, 8, 0, 0, TimeSpan.Zero);
        List<FakePost> posts = [new() { Id = -3, DateAdded = today }, new() { Id = -2, DateAdded = today }, new() { Id = -1, DateAdded = today }];
        var handler = await CreateHandlerAsync(posts, [AscendingId]);
        var firstPage = await handler.Handle(new TestCursorPagedQuery(2), CancellationToken.None);
        var lastPage = await handler.Handle(new TestCursorPagedQuery(2, firstPage.NextCursor), CancellationToken.None);

        // Act
        var firstPageAgain = await handler.Handle(new TestCursorPagedQuery(2, lastPage.PrevCursor), CancellationToken.None);

        // Assert
        Assert.Equal([-3, -2], firstPage.Items.Select(x => x.Id));
        Assert.Equal("~-2", firstPage.NextCursor);
        Assert.Equal([-1], lastPage.Items.Select(x => x.Id));
        Assert.Null(lastPage.NextCursor);
        Assert.Equal("-~-1", lastPage.PrevCursor);
        Assert.Equal([-3, -2], firstPageAgain.Items.Select(x => x.Id));
    }

    [Fact]
    public void MapCursorKeysToEntity_KeysAreViewProperties_MapsToEntityProperties()
    {
        // Arrange
        OrderBySegment[] keys = [DescendingDateAdded, DescendingId];

        // Act
        var entityKeys = TestCursorPagedQueryHandler.MapCursorKeysForTest(keys);

        // Assert
        Assert.NotNull(entityKeys);
        Assert.Equal(
            [nameof(FakePost.DateAdded), nameof(FakePost.Id)],
            entityKeys.Select(key => ((MemberExpression)key.PropertyExpression.Body).Member.Name));
        Assert.Equal([true, true], entityKeys.Select(key => key.IsDesc));
        Assert.All(entityKeys, key => Assert.Equal(typeof(FakePost), key.PropertyExpression.Parameters[0].Type));
    }

    [Fact]
    public void MapCursorKeysToEntity_KeyIsNotAProperty_ReturnsNull()
    {
        // Arrange
        var convertedKey = OrderBySegment.Create<FakePostDto, long>(false, x => x.Id);

        // Act
        var entityKeys = TestCursorPagedQueryHandler.MapCursorKeysForTest([convertedKey]);

        // Assert
        Assert.Null(entityKeys);
    }

    [Fact]
    public async Task Handle_PlainEncodingWithMultipleKeys_ThrowsAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [DescendingDateAdded, DescendingId]);

        // Act
        var action = () => handler.Handle(new TestCursorPagedQuery(2), CancellationToken.None);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(action);
    }

    [Fact]
    public async Task Handle_EmptyKeys_ThrowsAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, []);

        // Act
        var action = () => handler.Handle(new TestCursorPagedQuery(2), CancellationToken.None);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(action);
    }

    [Fact]
    public async Task Handle_Filtered_OnlyMatchingItemsAsync()
    {
        // Arrange
        var posts = CreatePosts();
        var handler = await CreateHandlerAsync(posts, [AscendingId], filter: x => x.Id % 2 == 0);
        var firstPage = await handler.Handle(new TestCursorPagedQuery(2), CancellationToken.None);

        // Act
        var secondPage = await handler.Handle(new TestCursorPagedQuery(2, firstPage.NextCursor), CancellationToken.None);

        // Assert
        Assert.Equal([2, 4], firstPage.Items.Select(x => x.Id));
        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal("4", firstPage.NextCursor);
        Assert.Null(firstPage.PrevCursor);
        Assert.Equal([6], secondPage.Items.Select(x => x.Id));
        Assert.Null(secondPage.NextCursor);
    }

    private static List<FakePost> CreatePosts()
    {
        var today = new DateTimeOffset(2026, 1, 10, 8, 0, 0, TimeSpan.Zero);
        var yesterday = today.AddDays(-1);
        var twoDaysAgo = today.AddDays(-2);
        return
        [
            new FakePost { Id = 1, DateAdded = today },
            new FakePost { Id = 2, DateAdded = today },
            new FakePost { Id = 3, DateAdded = today },
            new FakePost { Id = 4, DateAdded = yesterday },
            new FakePost { Id = 5, DateAdded = yesterday },
            new FakePost { Id = 6, DateAdded = twoDaysAgo },
            new FakePost { Id = 7, DateAdded = twoDaysAgo },
        ];
    }

    private static async Task<TestCursorPagedQueryHandler> CreateHandlerAsync(
        ICollection<FakePost> posts,
        IReadOnlyList<OrderBySegment> cursorKeys,
        CursorEncoding cursorEncoding = CursorEncoding.Plain,
        Expression<Func<FakePost, bool>>? filter = null)
    {
        var options = new DbContextOptionsBuilder<FakeDbContext>()
            .UseInMemoryDatabase(nameof(CursorPagedQueryHandlerTests) + Guid.NewGuid())
            .Options;
        var context = new FakeDbContext(options);
        context.AddRange(posts);
        await context.SaveChangesAsync();
        return new TestCursorPagedQueryHandler(context, cursorKeys, cursorEncoding, filter);
    }
}
