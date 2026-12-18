using System.Net;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Cnblogs.Architecture.IntegrationTests;

public class ControllerCursorPagingTests
{
    private const string Route = "/api/v1/mvc/articles/by-cursor";

    [Fact]
    public async Task CursorPagedQuery_LimitAndCursorBoundFromQueryStringAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act — limit and cursor are plain properties of the query, MVC binds them without a custom binder.
        var response = await builder.CreateClient().GetFromJsonAsync<CursorPagedList<ArticleDto>>($"{Route}?limit=2&cursor=2");

        // Assert
        Assert.NotNull(response);
        Assert.Equal([3, 4], response.Items.Select(x => x.Id));
        Assert.Equal("4", response.NextCursor);
        Assert.Equal("-3", response.PrevCursor);
        Assert.Equal(5, response.TotalCount);
    }

    [Fact]
    public async Task CursorPagedQuery_PrevCursorBoundFromQueryStringAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetFromJsonAsync<CursorPagedList<ArticleDto>>($"{Route}?limit=2&cursor=-3");

        // Assert
        Assert.NotNull(response);
        Assert.Equal([1, 2], response.Items.Select(x => x.Id));
        Assert.Null(response.PrevCursor);
        Assert.False(response.HasPrev);
    }

    [Fact]
    public async Task CursorPagedQuery_NoLimit_AllItemsAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetFromJsonAsync<CursorPagedList<ArticleDto>>(Route);

        // Assert — the limit is optional, leaving it out returns everything.
        Assert.NotNull(response);
        Assert.Equal(5, response.Items.Count);
        Assert.Equal(5, response.TotalCount);
    }

    [Fact]
    public async Task CursorPagedQuery_LimitInvalid_BadRequestAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetAsync($"{Route}?limit=abc");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
