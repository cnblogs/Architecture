using System.Net;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Cnblogs.Architecture.IntegrationTests;

public class CompositionTests
{
    private const string CompositionRoute = "/api/v1/orchestration/strings/1";

    [Fact]
    public async Task MinimalApi_Found_OkAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetAsync(CompositionRoute);
        var content = await response.Content.ReadFromJsonAsync<string>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("HELLO", content);
    }

    [Fact]
    public async Task MinimalApi_NotFound_NotFoundAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetAsync(CompositionRoute + "?found=false");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("", HttpStatusCode.OK)]
    [InlineData("?found=false", HttpStatusCode.NotFound)]
    public async Task MinimalApi_Head_StatusCodeAsync(string query, HttpStatusCode expected)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var request = new HttpRequestMessage(HttpMethod.Head, CompositionRoute + query);

        // Act
        var response = await builder.CreateClient().SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        // Assert
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task CursorPagedComposition_WrapsPagedQueryAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient()
            .GetFromJsonAsync<CursorPagedList<ArticleDto>>("/api/v1/articles/wrapped-by-cursor?limit=2");

        // Assert
        Assert.NotNull(response);
        Assert.Equal([1], response.Items.Select(x => x.Id));
        Assert.Equal(1, response.TotalCount);
        Assert.Null(response.NextCursor);
        Assert.False(response.HasNext);
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
    }

    [Fact]
    public async Task CursorPagedComposition_PrevCursor_ReturnsItemsBeforeCursorAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act — the only article lies before offset 1, so it makes up the whole previous page.
        var response = await builder.CreateClient()
            .GetFromJsonAsync<CursorPagedList<ArticleDto>>("/api/v1/articles/wrapped-by-cursor?limit=1&cursor=-1");

        // Assert
        Assert.NotNull(response);
        Assert.Equal([1], response.Items.Select(x => x.Id));
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
        Assert.Equal("1", response.NextCursor);
        Assert.True(response.HasNext);
    }
}
