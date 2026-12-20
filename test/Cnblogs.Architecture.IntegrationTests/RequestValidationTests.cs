using System.Net;
using System.Net.Http.Headers;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Cnblogs.Architecture.IntegrationTests;

public class RequestValidationTests
{
    [Theory]
    [InlineData("/api/v1/validated-articles/0")]
    [InlineData("/api/v1/orchestration/articles/0")]
    public async Task MinimalApi_InvalidValidatableRequest_BadRequestAsync(string route)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetAsync(route);

        // Assert — the response of a Query or Composition can not carry validation errors, they are reported like a command's.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Id must be greater than 0.", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/v1/validated-articles/0")]
    [InlineData("/api/v1/orchestration/articles/0")]
    public async Task MinimalApi_InvalidValidatableRequest_ProblemDetailsAsync(string route)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>().WithWebHostBuilder(
            w => w.ConfigureTestServices(s => s.AddCqrs(typeof(GetValidatedArticleQuery).Assembly).UseProblemDetails()));

        // Act
        var response = await builder.CreateClient().GetAsync(route);
        var content = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(content);
        Assert.Equal(["Id must be greater than 0."], content.Errors["Id"]);
    }

    [Theory]
    [InlineData("/api/v1/validated-articles/0")]
    [InlineData("/api/v1/orchestration/articles/0")]
    public async Task MinimalApi_InvalidValidatableRequest_CqrsErrorBodyAsync(string route)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/cqrs"));

        // Act
        var response = await client.GetAsync(route);
        var content = await response.Content.ReadFromJsonAsync<CommandResponse>();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(content);
        Assert.True(content.IsValidationError);
        var error = Assert.Single(content.ValidationErrors);
        Assert.Equal("Id must be greater than 0.", error.Message);
        Assert.Equal(nameof(GetValidatedArticleQuery.Id), error.ParameterName);
    }

    [Theory]
    [InlineData("/api/v1/validated-articles/1")]
    [InlineData("/api/v1/orchestration/articles/1")]
    public async Task MinimalApi_ValidValidatableRequest_OkAsync(string route)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetFromJsonAsync<ArticleDto>(route);

        // Assert — a request that passes validation behaves as before.
        Assert.NotNull(response);
        Assert.Equal(1, response.Id);
    }

    [Fact]
    public async Task MinimalApi_ValidValidatableRequest_NotFoundAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetAsync("/api/v1/validated-articles/2");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/mvc/validated-articles/0")]
    [InlineData("/api/v1/mvc/orchestration/validated-articles/0")]
    public async Task Mvc_InvalidValidatableRequest_BadRequestAsync(string route)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetAsync(route);

        // Assert — the exception filter of ApiControllerBase maps the errors the way it maps a failed command.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Id must be greater than 0.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Mvc_InvalidValidatableRequest_ProblemDetailsAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>().WithWebHostBuilder(
            w => w.ConfigureTestServices(s => s.AddCqrs(typeof(GetValidatedArticleQuery).Assembly).UseProblemDetails()));

        // Act
        var response = await builder.CreateClient().GetAsync("/api/v1/mvc/validated-articles/0");
        var content = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        // Assert — the error goes under the model state entry of the route parameter "id": MVC matches it case-insensitively.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(content);
        Assert.Equal(["Id must be greater than 0."], content.Errors["id"]);
    }

    [Fact]
    public async Task Mvc_InvalidValidatableRequest_CqrsErrorBodyAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/cqrs"));

        // Act
        var response = await client.GetAsync("/api/v1/mvc/validated-articles/0");
        var content = await response.Content.ReadFromJsonAsync<CommandResponse>();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(content);
        Assert.True(content.IsValidationError);
    }

    [Theory]
    [InlineData("/api/v1/mvc/validated-articles/1")]
    [InlineData("/api/v1/mvc/orchestration/validated-articles/1")]
    public async Task Mvc_ValidValidatableRequest_OkAsync(string route)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().GetFromJsonAsync<ArticleDto>(route);

        // Assert — a request that passes validation behaves as before.
        Assert.NotNull(response);
        Assert.Equal(1, response.Id);
    }
}
