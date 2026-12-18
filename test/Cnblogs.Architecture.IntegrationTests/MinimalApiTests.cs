using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Cnblogs.Architecture.IntegrationTests;

public class MinimalApiTests
{
    [Fact]
    public async Task Unicode_ResponseJsonWithChineseChars_RemainUnencodedAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetAsync("/api/v1/articles");
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        Assert.Contains("开发者", content);
    }

    [Fact]
    public async Task Pagination_FromRouteValues_SucceedAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        int pageIndex = 1, pageSize = 10;

        // Act
        var response = await builder.CreateClient().GetAsync($"/api/v1/articles/page:{pageIndex}-{pageSize}");
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        Assert.Contains($"\"pageIndex\":{pageIndex}", content);
        Assert.Contains($"\"pageSize\":{pageSize}", content);
    }

    [Fact]
    public async Task CursorPagination_FollowCursors_WalksAllItemsAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var firstPage = await client.GetFromJsonAsync<CursorPagedList<ArticleDto>>("/api/v1/articles/by-cursor?limit=2");
        var secondPage = await client.GetFromJsonAsync<CursorPagedList<ArticleDto>>(
            $"/api/v1/articles/by-cursor?limit=2&cursor={firstPage!.NextCursor}");
        var lastPage = await client.GetFromJsonAsync<CursorPagedList<ArticleDto>>(
            $"/api/v1/articles/by-cursor?limit=2&cursor={secondPage!.NextCursor}");

        // Assert
        Assert.Equal([1, 2], firstPage.Items.Select(x => x.Id));
        Assert.Equal("2", firstPage.NextCursor);
        Assert.True(firstPage.HasNext);
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal(5, firstPage.TotalCount);
        Assert.Equal([3, 4], secondPage.Items.Select(x => x.Id));
        Assert.Equal("4", secondPage.NextCursor);
        Assert.Equal("-3", secondPage.PrevCursor);
        Assert.True(secondPage.HasPrev);
        Assert.Equal(5, secondPage.TotalCount);
        Assert.Equal([5], lastPage!.Items.Select(x => x.Id));
        Assert.Null(lastPage.NextCursor);
        Assert.False(lastPage.HasNext);
    }

    [Fact]
    public async Task CursorPagination_PrevCursor_ReturnsPreviousPageAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var lastPage = await client.GetFromJsonAsync<CursorPagedList<ArticleDto>>("/api/v1/articles/by-cursor?limit=2&cursor=4");
        var middlePage = await client.GetFromJsonAsync<CursorPagedList<ArticleDto>>(
            $"/api/v1/articles/by-cursor?limit=2&cursor={lastPage!.PrevCursor}");
        var firstPage = await client.GetFromJsonAsync<CursorPagedList<ArticleDto>>(
            $"/api/v1/articles/by-cursor?limit=2&cursor={middlePage!.PrevCursor}");

        // Assert — prevCursor is passed back as cursor, each page comes back in its original order.
        Assert.Equal([5], lastPage.Items.Select(x => x.Id));
        Assert.Null(lastPage.NextCursor);
        Assert.Equal("-5", lastPage.PrevCursor);
        Assert.True(lastPage.HasPrev);
        Assert.Equal([3, 4], middlePage.Items.Select(x => x.Id));
        Assert.Equal("-3", middlePage.PrevCursor);
        Assert.Equal("4", middlePage.NextCursor);
        Assert.Equal([1, 2], firstPage!.Items.Select(x => x.Id));
        Assert.Null(firstPage.PrevCursor);
        Assert.False(firstPage.HasPrev);
        Assert.Equal("2", firstPage.NextCursor);
    }

    [Fact]
    public async Task CursorPagination_PrevCursorAtFirstItem_EmptyPageWithNextCursorAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient()
            .GetFromJsonAsync<CursorPagedList<ArticleDto>>("/api/v1/articles/by-cursor?limit=2&cursor=-1");

        // Assert — nothing lies before the first item, the empty page still tells the way back.
        Assert.NotNull(response);
        Assert.Empty(response.Items);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
        Assert.Equal("1", response.NextCursor);
        Assert.True(response.HasNext);
    }

    [Fact]
    public async Task CursorPagination_NoLimit_AllItemsAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient()
            .GetFromJsonAsync<CursorPagedList<ArticleDto>>("/api/v1/articles/by-cursor");

        // Assert
        Assert.NotNull(response);
        Assert.Equal(5, response.Items.Count);
        Assert.Equal(5, response.TotalCount);
        Assert.Null(response.NextCursor);
        Assert.False(response.HasNext);
    }

    [Fact]
    public async Task CursorPagination_EscapedCursor_IsDecodedAsync()
    {
        // Arrange — a value starting with - is escaped with ~, which needs no URL encoding.
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient()
            .GetFromJsonAsync<CursorPagedList<ArticleDto>>("/api/v1/articles/by-cursor?limit=2&cursor=~-1");

        // Assert — the cursor points after id -1, so the page is the first one.
        Assert.NotNull(response);
        Assert.Equal([1, 2], response.Items.Select(x => x.Id));
        Assert.Equal("2", response.NextCursor);
        Assert.Equal("-1", response.PrevCursor);
    }

    [Theory]
    [InlineData("not-a-number")]
    [InlineData("-not-a-number")]
    public async Task CursorPagination_InvalidCursor_StartsFromFirstPageAsync(string cursor)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient()
            .GetFromJsonAsync<CursorPagedList<ArticleDto>>($"/api/v1/articles/by-cursor?limit=2&cursor={cursor}");

        // Assert
        Assert.NotNull(response);
        Assert.Equal([1, 2], response.Items.Select(x => x.Id));
        Assert.Equal("2", response.NextCursor);
        Assert.Null(response.PrevCursor);
    }
}
