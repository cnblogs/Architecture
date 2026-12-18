using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using MediatR;
using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Cqrs;

public class CursorPagedCompositionHandlerTests
{
    private static readonly string[] Items = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "10"];

    private static readonly Func<IReadOnlyList<string>, IReadOnlyList<string>> KeepsEvenNumbers =
        items => items.Where(x => int.Parse(x) % 2 == 0).ToList();

    private sealed record TestPagedQuery(PagingParams? PagingParams, string? OrderByString = null) : IPageableQuery<string>;

    private sealed record TestComposition(int? Limit = null, string? Cursor = null) : ICursorPagedComposition<string>;

    // 直接包装：不过滤，总数是底层查询的总数。
    private class WrappingHandler(ISender sender, int innerPageSize = 0)
        : CursorPagedCompositionHandlerBase<TestComposition, TestPagedQuery, string>(sender)
    {
        /// <inheritdoc />
        protected override TestPagedQuery CreatePageQuery(TestComposition request, PagingParams? pagingParams)
        {
            return new TestPagedQuery(pagingParams);
        }

        /// <inheritdoc />
        protected override int GetInnerPageSize(int limit)
        {
            return innerPageSize > 0 ? innerPageSize : limit;
        }
    }

    // 不过滤，但总数由自己决定。
    private sealed class FixedTotalCountHandler(ISender sender, int totalCount) : WrappingHandler(sender)
    {
        public int TotalCountCalls { get; private set; }

        /// <inheritdoc />
        protected override Task<int?> GetTotalCountAsync(
            TestComposition request,
            PagedList<string> page,
            CancellationToken cancellationToken)
        {
            TotalCountCalls++;
            return Task.FromResult<int?>(totalCount);
        }
    }

    // 过滤，但没有覆写总数，仍然返回底层查询的总数。
    private class FilteringHandler(
        ISender sender,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> filter,
        int innerPageSize = 0)
        : WrappingHandler(sender, innerPageSize)
    {
        /// <inheritdoc />
        protected override Task<IReadOnlyList<string>> FilterAsync(
            TestComposition request,
            IReadOnlyList<string> items,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(filter(items));
        }
    }

    // 过滤之后总数未知，覆写为 null。
    private sealed class FilteringWithoutTotalCountHandler(
        ISender sender,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> filter,
        int innerPageSize = 0)
        : FilteringHandler(sender, filter, innerPageSize)
    {
        public int TotalCountCalls { get; private set; }

        /// <inheritdoc />
        protected override Task<int?> GetTotalCountAsync(
            TestComposition request,
            PagedList<string> page,
            CancellationToken cancellationToken)
        {
            TotalCountCalls++;
            return Task.FromResult<int?>(null);
        }
    }

    [Fact]
    public async Task Handle_NoLimit_AllItemsWithTotalCountAsync()
    {
        // Arrange
        var sender = CreateSender();
        var handler = new WrappingHandler(sender);

        // Act
        var response = await handler.Handle(new TestComposition(), CancellationToken.None);

        // Assert
        Assert.NotNull(response);
        Assert.Equal(Items, response.Items);
        Assert.Equal(Items.Length, response.TotalCount);
        Assert.Null(response.NextCursor);
        Assert.False(response.HasNext);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
        await sender.Received(1).Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ZeroLimit_TotalCountOnlyAsync()
    {
        // Arrange
        var sender = CreateSender();
        var handler = new WrappingHandler(sender);

        // Act
        var response = await handler.Handle(new TestComposition(0), CancellationToken.None);

        // Assert
        Assert.NotNull(response);
        Assert.Empty(response.Items);
        Assert.Equal(Items.Length, response.TotalCount);
        Assert.Null(response.NextCursor);
        Assert.Null(response.PrevCursor);
        await sender.Received(1)
            .Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == new PagingParams(1, 0)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_FirstPage_LimitItemsAndNextCursorWithoutPrevCursorAsync()
    {
        // Arrange
        var sender = CreateSender();
        var handler = new WrappingHandler(sender);

        // Act
        var response = await handler.Handle(new TestComposition(3), CancellationToken.None);

        // Assert — the first page has no previous page.
        Assert.NotNull(response);
        Assert.Equal(["1", "2", "3"], response.Items);
        Assert.Equal("3", response.NextCursor);
        Assert.True(response.HasNext);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
        Assert.Equal(Items.Length, response.TotalCount);
        await sender.Received(1)
            .Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == new PagingParams(1, 3)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_FollowNextCursors_WalksAllItemsAsync()
    {
        // Arrange
        var handler = new WrappingHandler(CreateSender());
        var items = new List<string>();
        string? cursor = null;

        // Act
        do
        {
            var response = await handler.Handle(new TestComposition(3, cursor), CancellationToken.None);
            Assert.Equal(Items.Length, response!.TotalCount);
            items.AddRange(response.Items);
            cursor = response.NextCursor;
        }
        while (cursor != null);

        // Assert
        Assert.Equal(Items, items);
    }

    [Fact]
    public async Task Handle_ExactMultiple_LastPageHasNoNextCursorAsync()
    {
        // Arrange
        var handler = new WrappingHandler(CreateSender());
        var firstPage = await handler.Handle(new TestComposition(5), CancellationToken.None);

        // Act
        var lastPage = await handler.Handle(new TestComposition(5, firstPage!.NextCursor), CancellationToken.None);

        // Assert
        Assert.Equal("5", firstPage.NextCursor);
        Assert.Equal(["6", "7", "8", "9", "10"], lastPage!.Items);
        Assert.Null(lastPage.NextCursor);
        Assert.False(lastPage.HasNext);
        Assert.Equal("-5", lastPage.PrevCursor);
        Assert.True(lastPage.HasPrev);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-abc")]
    [InlineData(null)]
    public async Task Handle_InvalidOrMissingCursor_StartsFromFirstItemAsync(string? cursor)
    {
        // Arrange
        var handler = new WrappingHandler(CreateSender());

        // Act
        var response = await handler.Handle(new TestComposition(3, cursor), CancellationToken.None);

        // Assert
        Assert.Equal(["1", "2", "3"], response!.Items);
        Assert.Equal("3", response.NextCursor);
        Assert.Null(response.PrevCursor);
    }

    [Fact]
    public async Task Handle_PrevCursor_ReturnsPreviousPageAsync()
    {
        // Arrange
        var sender = CreateSender();
        var handler = new WrappingHandler(sender);
        var secondPage = await handler.Handle(new TestComposition(3, "3"), CancellationToken.None);

        // Act
        var firstPage = await handler.Handle(new TestComposition(3, secondPage!.PrevCursor), CancellationToken.None);

        // Assert — the cursor is the offset where the page starts, negated for the page before it.
        Assert.Equal(["4", "5", "6"], secondPage.Items);
        Assert.Equal("-3", secondPage.PrevCursor);
        Assert.True(secondPage.HasPrev);
        Assert.Equal(["1", "2", "3"], firstPage!.Items);
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("3", firstPage.NextCursor);
        Assert.True(firstPage.HasNext);
        await sender.Received(1)
            .Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == new PagingParams(1, 3)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_FollowPrevCursors_WalksBackToFirstPageAsync()
    {
        // Arrange — walk to the end first, then follow the previous cursors back to the beginning.
        var handler = new WrappingHandler(CreateSender());
        string? cursor = null;
        CursorPagedList<string>? lastPage;
        do
        {
            lastPage = await handler.Handle(new TestComposition(4, cursor), CancellationToken.None);
            cursor = lastPage!.NextCursor;
        }
        while (cursor != null);

        // Act
        var items = new List<string>();
        cursor = lastPage.PrevCursor;
        while (cursor != null)
        {
            var page = await handler.Handle(new TestComposition(4, cursor), CancellationToken.None);
            items.AddRange(page!.Items);
            cursor = page.PrevCursor;
        }

        // Assert — the forward pages are [1..4], [5..8] and [9, 10].
        Assert.Equal(["9", "10"], lastPage.Items);
        Assert.Equal(["5", "6", "7", "8", "1", "2", "3", "4"], items);
    }

    [Fact]
    public async Task Handle_PrevCursor_LargerInnerPageSize_ReturnsPreviousPageAsync()
    {
        // Arrange — the cursor is an offset into the underlying items, so it stays valid whatever page size is used to fetch.
        var secondPage = await new WrappingHandler(CreateSender(), innerPageSize: 4).Handle(
            new TestComposition(3, "3"),
            CancellationToken.None);
        var sender = CreateSender();
        var handler = new WrappingHandler(sender, innerPageSize: 4);

        // Act
        var firstPage = await handler.Handle(new TestComposition(3, secondPage!.PrevCursor), CancellationToken.None);

        // Assert
        Assert.Equal(["4", "5", "6"], secondPage.Items);
        Assert.Equal("-3", secondPage.PrevCursor);
        Assert.Equal(["1", "2", "3"], firstPage!.Items);
        Assert.Null(firstPage.PrevCursor);
        Assert.Equal("3", firstPage.NextCursor);
        await sender.Received(1)
            .Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == new PagingParams(1, 4)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_BackwardAtFirstItem_ReturnsTheItemsBeforeTheCursorAsync()
    {
        // Arrange
        var handler = new WrappingHandler(CreateSender());

        // Act
        var response = await handler.Handle(new TestComposition(3, "-1"), CancellationToken.None);

        // Assert — only the first item lies before offset 1.
        Assert.Equal(["1"], response!.Items);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
        Assert.Equal("1", response.NextCursor);
        Assert.True(response.HasNext);
    }

    [Fact]
    public async Task Handle_Backward_FewerItemsThanLimit_ReturnsAllItemsBeforeCursorAsync()
    {
        // Arrange
        var handler = new WrappingHandler(CreateSender());

        // Act
        var response = await handler.Handle(new TestComposition(5, "-5"), CancellationToken.None);

        // Assert
        Assert.Equal(["1", "2", "3", "4", "5"], response!.Items);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
        Assert.Equal("5", response.NextCursor);
    }

    [Fact]
    public async Task Handle_Backward_MoreItemsBeforeCursor_PrevCursorPointsFurtherBackAsync()
    {
        // Arrange
        var handler = new WrappingHandler(CreateSender());

        // Act
        var secondPage = await handler.Handle(new TestComposition(4, "-8"), CancellationToken.None);
        var firstPage = await handler.Handle(new TestComposition(4, secondPage!.PrevCursor), CancellationToken.None);

        // Assert — nothing lies before the first page, whether it was reached forwards or backwards.
        Assert.Equal(["5", "6", "7", "8"], secondPage.Items);
        Assert.Equal("-4", secondPage.PrevCursor);
        Assert.True(secondPage.HasPrev);
        Assert.Equal("8", secondPage.NextCursor);
        Assert.Equal(["1", "2", "3", "4"], firstPage!.Items);
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("4", firstPage.NextCursor);
    }

    [Fact]
    public async Task Handle_Backward_StaleCursorBeyondEnd_ContinuesFromEndOfDataAsync()
    {
        // Arrange — items were removed since the cursor was issued, so the page it points at is beyond the data.
        var handler = new WrappingHandler(CreateSender());

        // Act
        var response = await handler.Handle(new TestComposition(3, "-100"), CancellationToken.None);

        // Assert — the page ends at the last item instead.
        Assert.Equal(["8", "9", "10"], response!.Items);
        Assert.Equal("-7", response.PrevCursor);
        Assert.Equal("100", response.NextCursor);
    }

    [Fact]
    public async Task Handle_Forward_StaleCursorBeyondEnd_EmptyPageWithPrevCursorAsync()
    {
        // Arrange — items were removed since the cursor was issued, so nothing is left after it.
        var handler = new WrappingHandler(CreateSender());

        // Act
        var response = await handler.Handle(new TestComposition(3, "100"), CancellationToken.None);

        // Assert — the empty page still tells the way back to where the caller came from.
        Assert.Empty(response!.Items);
        Assert.Null(response.NextCursor);
        Assert.False(response.HasNext);
        Assert.Equal("-100", response.PrevCursor);
        Assert.True(response.HasPrev);
    }

    [Fact]
    public async Task Handle_BackwardFiltered_ScansUnderlyingPagesBackwardsAsync()
    {
        // Arrange — only the even items are kept, so two underlying pages are needed to collect two items before offset 5.
        var secondPage = await new FilteringHandler(CreateSender(), KeepsEvenNumbers).Handle(
            new TestComposition(2, "4"),
            CancellationToken.None);
        var sender = CreateSender();
        var handler = new FilteringHandler(sender, KeepsEvenNumbers);

        // Act
        var firstPage = await handler.Handle(new TestComposition(2, secondPage!.PrevCursor), CancellationToken.None);

        // Assert
        Assert.Equal(["6", "8"], secondPage.Items);
        Assert.Equal("-5", secondPage.PrevCursor);
        Assert.Equal(["2", "4"], firstPage!.Items);
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("5", firstPage.NextCursor);
        await sender.Received(1).Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == new PagingParams(3, 2)), Arg.Any<CancellationToken>());
        await sender.Received(1).Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == new PagingParams(2, 2)), Arg.Any<CancellationToken>());
        await sender.Received(1).Send(Arg.Is<TestPagedQuery>(q => q.PagingParams == new PagingParams(1, 2)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_BackwardFiltered_ReturnsFilteredItemsBeforeCursorAsync()
    {
        // Arrange — the underlying page before the cursor keeps ["2", "3"] after "1" is dropped, exactly the two items asked for.
        var handler = new FilteringHandler(CreateSender(), items => items.Where(x => x != "1").ToList(), innerPageSize: 4);
        var secondPage = await handler.Handle(new TestComposition(2, "3"), CancellationToken.None);

        // Act
        var firstPage = await handler.Handle(new TestComposition(2, secondPage!.PrevCursor), CancellationToken.None);

        // Assert — nothing kept lies before "2", so there is no previous page even though offset 0 was not reached.
        Assert.Equal(["4", "5"], secondPage.Items);
        Assert.Equal("-3", secondPage.PrevCursor);
        Assert.Equal(["2", "3"], firstPage!.Items);
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("3", firstPage.NextCursor);
    }

    [Fact]
    public async Task Handle_TotalCountOverridden_Paged_ReturnsGivenTotalCountAsync()
    {
        // Arrange
        var handler = new FixedTotalCountHandler(CreateSender(), totalCount: 9999);

        // Act
        var response = await handler.Handle(new TestComposition(3), CancellationToken.None);

        // Assert
        Assert.Equal(["1", "2", "3"], response!.Items);
        Assert.Equal(9999, response.TotalCount);
        Assert.Equal(1, handler.TotalCountCalls);
    }

    [Fact]
    public async Task Handle_TotalCountOverridden_Backward_ReturnsGivenTotalCountAsync()
    {
        // Arrange
        var handler = new FixedTotalCountHandler(CreateSender(), totalCount: 9999);

        // Act
        var response = await handler.Handle(new TestComposition(3, "-3"), CancellationToken.None);

        // Assert — the total count is still requested once when paging backwards.
        Assert.Equal(["1", "2", "3"], response!.Items);
        Assert.Equal(9999, response.TotalCount);
        Assert.Equal(1, handler.TotalCountCalls);
    }

    [Fact]
    public async Task Handle_TotalCountOverridden_NoLimit_ReturnsGivenTotalCountAsync()
    {
        // Arrange
        var handler = new FixedTotalCountHandler(CreateSender(), totalCount: 9999);

        // Act
        var response = await handler.Handle(new TestComposition(), CancellationToken.None);

        // Assert
        Assert.Equal(Items.Length, response!.Items.Count);
        Assert.Equal(9999, response.TotalCount);
        Assert.Equal(1, handler.TotalCountCalls);
    }

    [Fact]
    public async Task Handle_TotalCountOverridden_ZeroLimit_ReturnsGivenTotalCountAsync()
    {
        // Arrange
        var handler = new FixedTotalCountHandler(CreateSender(), totalCount: 9999);

        // Act
        var response = await handler.Handle(new TestComposition(0), CancellationToken.None);

        // Assert
        Assert.Empty(response!.Items);
        Assert.Equal(9999, response.TotalCount);
        Assert.Equal(1, handler.TotalCountCalls);
    }

    [Fact]
    public async Task Handle_FilteredWithoutTotalCountOverride_ReturnsUnderlyingTotalCountAsync()
    {
        // Arrange — the handler filters but does not override GetTotalCountAsync, so the total count of the underlying query is returned.
        var handler = new FilteringHandler(CreateSender(), KeepsEvenNumbers);

        // Act
        var response = await handler.Handle(new TestComposition(2), CancellationToken.None);

        // Assert
        Assert.Equal(["2", "4"], response!.Items);
        Assert.Equal(Items.Length, response.TotalCount);
    }

    [Fact]
    public async Task Handle_TotalCountOverridden_CalledOnceWhenSeveralPagesFetchedAsync()
    {
        // Arrange — two underlying pages are scanned, the total count is still requested once.
        var handler = new FilteringWithoutTotalCountHandler(CreateSender(), items => items.Where(x => x == "10").ToList());

        // Act
        var response = await handler.Handle(new TestComposition(5), CancellationToken.None);

        // Assert
        Assert.Equal(["10"], response!.Items);
        Assert.Null(response.NextCursor);
        Assert.Null(response.TotalCount);
        Assert.Equal(1, handler.TotalCountCalls);
    }

    [Fact]
    public async Task Handle_TotalCountUnknown_FetchesPagesUntilLimitSatisfiedAsync()
    {
        // Arrange
        var sender = CreateSender();
        var handler = new FilteringWithoutTotalCountHandler(sender, KeepsEvenNumbers);

        // Act
        var response = await handler.Handle(new TestComposition(2), CancellationToken.None);

        // Assert
        Assert.Equal(["2", "4"], response!.Items);
        Assert.Equal("4", response.NextCursor);
        Assert.True(response.HasNext);
        Assert.Null(response.TotalCount);
        await sender.Received(2).Send(Arg.Any<TestPagedQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TotalCountUnknown_FollowNextCursors_WalksAllMatchingItemsAsync()
    {
        // Arrange
        var handler = new FilteringWithoutTotalCountHandler(CreateSender(), KeepsEvenNumbers);
        var items = new List<string>();
        string? cursor = null;

        // Act
        do
        {
            var response = await handler.Handle(new TestComposition(2, cursor), CancellationToken.None);
            Assert.Null(response!.TotalCount);
            items.AddRange(response.Items);
            cursor = response.NextCursor;
        }
        while (cursor != null);

        // Assert
        Assert.Equal(["2", "4", "6", "8", "10"], items);
    }

    [Fact]
    public async Task Handle_TotalCountUnknown_FollowPrevCursors_WalksAllMatchingItemsBackwardsAsync()
    {
        // Arrange — walk to the end first, then follow the previous cursors back to the beginning.
        var handler = new FilteringWithoutTotalCountHandler(CreateSender(), KeepsEvenNumbers);
        string? cursor = null;
        CursorPagedList<string>? lastPage;
        do
        {
            lastPage = await handler.Handle(new TestComposition(2, cursor), CancellationToken.None);
            cursor = lastPage!.NextCursor;
        }
        while (cursor != null);

        // Act
        var items = new List<string>();
        cursor = lastPage.PrevCursor;
        while (cursor != null)
        {
            var page = await handler.Handle(new TestComposition(2, cursor), CancellationToken.None);
            items.AddRange(page!.Items);
            cursor = page.PrevCursor;
        }

        // Assert — the forward pages are [2, 4], [6, 8] and [10], so nothing is missed or repeated.
        Assert.Equal(["10"], lastPage.Items);
        Assert.Equal(["6", "8", "2", "4"], items);
    }

    [Fact]
    public async Task Handle_FilteredWithExcessKeptItems_ResumesAtFirstUnreturnedItemAsync()
    {
        // Arrange
        var handler = new FilteringHandler(
            CreateSender(),
            items => items.Where(x => x != "1").ToList(),
            innerPageSize: 4);

        // Act
        var response = await handler.Handle(new TestComposition(2), CancellationToken.None);

        // Assert — the underlying page keeps ["2", "3", "4"], only two are returned, the next call resumes at "4".
        Assert.Equal(["2", "3"], response!.Items);
        Assert.Equal("3", response.NextCursor);
        Assert.Null(response.PrevCursor);
    }

    [Fact]
    public async Task Handle_FilteredWithExcessKeptItems_FollowNextCursors_WalksAllMatchingItemsAsync()
    {
        // Arrange
        var handler = new FilteringHandler(
            CreateSender(),
            items => items.Where(x => x != "1").ToList(),
            innerPageSize: 4);
        var items = new List<string>();
        string? cursor = null;

        // Act
        do
        {
            var response = await handler.Handle(new TestComposition(2, cursor), CancellationToken.None);
            items.AddRange(response!.Items);
            cursor = response.NextCursor;
        }
        while (cursor != null);

        // Assert
        Assert.Equal(["2", "3", "4", "5", "6", "7", "8", "9", "10"], items);
    }

    [Fact]
    public async Task Handle_TotalCountUnknown_NoLimit_TotalCountIsNullAsync()
    {
        // Arrange
        var handler = new FilteringWithoutTotalCountHandler(CreateSender(), KeepsEvenNumbers);

        // Act
        var response = await handler.Handle(new TestComposition(), CancellationToken.None);

        // Assert
        Assert.Equal(["2", "4", "6", "8", "10"], response!.Items);
        Assert.Null(response.TotalCount);
    }

    [Fact]
    public async Task Handle_TotalCountUnknown_ZeroLimit_TotalCountIsNullAsync()
    {
        // Arrange — only the total count is asked for, the handler reports it as unknown.
        var handler = new FilteringWithoutTotalCountHandler(CreateSender(), KeepsEvenNumbers);

        // Act
        var response = await handler.Handle(new TestComposition(0), CancellationToken.None);

        // Assert
        Assert.NotNull(response);
        Assert.Empty(response.Items);
        Assert.Null(response.TotalCount);
    }

    [Fact]
    public async Task Handle_FilterReturnsForeignItem_ThrowsAsync()
    {
        // Arrange
        var handler = new FilteringHandler(CreateSender(), _ => ["2", "other"], innerPageSize: 4);

        // Act
        var action = () => handler.Handle(new TestComposition(1), CancellationToken.None);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(action);
    }

    [Fact]
    public async Task Handle_BackwardFilterReturnsForeignItem_ThrowsAsync()
    {
        // Arrange
        var handler = new FilteringHandler(CreateSender(), _ => ["2", "other"], innerPageSize: 4);

        // Act
        var action = () => handler.Handle(new TestComposition(1, "-3"), CancellationToken.None);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(action);
    }

    private static ISender CreateSender()
    {
        // Behaves like a pageable query handler: returns the requested page of Items, or everything when no paging is asked.
        var sender = Substitute.For<ISender>();
        sender.Send(Arg.Any<TestPagedQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var pagingParams = call.Arg<TestPagedQuery>().PagingParams;
                var items = pagingParams == null
                    ? Items
                    : Items.Skip((pagingParams.PageIndex - 1) * pagingParams.PageSize).Take(pagingParams.PageSize);
                return new PagedList<string>(items.ToList(), pagingParams, Items.Length);
            });
        return sender;
    }
}
