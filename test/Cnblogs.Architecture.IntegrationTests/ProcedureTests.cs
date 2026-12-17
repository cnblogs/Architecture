using System.Net;
using System.Net.Http.Headers;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Application.Commands;
using Cnblogs.Architecture.IntegrationTestProject.Application.Errors;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using Cnblogs.Architecture.IntegrationTestProject.Orchestration;
using Cnblogs.Architecture.IntegrationTestProject.Payloads;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Cnblogs.Architecture.IntegrationTests;

public class ProcedureTests
{
    private const string CreateProcedureRoute = "/api/v1/orchestration/strings";

    private const string UpdateProcedureRoute = "/api/v1/orchestration/strings/1:update";

    private const string MvcCreateProcedureRoute = "/api/v1/mvc/orchestration/strings";

    private const string MvcUpdateProcedureRoute = "/api/v1/mvc/orchestration/strings/1";

    public static IEnumerable<object[]> FailedSteps { get; } =
    [
        new object[] { new UpdatePayload(NeedValidationError: true), true },
        new object[] { new UpdatePayload(NeedExecutionError: true), false }
    ];

    [Fact]
    public async Task MinimalApi_SuccessWithoutView_NoContentAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(
            CreateProcedureRoute,
            new CreateStringProcedure(false, "data"));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task MinimalApi_SuccessWithView_RawResultAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(UpdateProcedureRoute, new UpdatePayload());
        var content = await response.Content.ReadFromJsonAsync<string>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Hello", content);
    }

    [Fact]
    public async Task MinimalApi_SuccessWithView_CqrsV2_ProcedureResponseAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/cqrs"));
        client.DefaultRequestHeaders.AppendCurrentCqrsVersion();

        // Act
        var response = await client.PostAsJsonAsync(UpdateProcedureRoute, new UpdatePayload());
        var content = await response.Content.ReadFromJsonAsync<ProcedureResponse<string>>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CqrsVersion() > 1);
        Assert.NotNull(content);
        Assert.True(content.IsSuccess());
        Assert.Equal("Hello", content.Response);
        Assert.Null(content.Failure);
    }

    [Fact]
    public async Task MinimalApi_MappedWithoutBody_SuccessWithViewAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().PutAsync(
            "/api/v1/orchestration/strings/1:updateWithoutBody?needValidationError=false&needExecutionError=false",
            null);
        var content = await response.Content.ReadFromJsonAsync<string>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Hello", content);
    }

    [Theory]
    [MemberData(nameof(FailedSteps))]
    public async Task MinimalApi_StepFailed_TextAsync(UpdatePayload payload, bool validationFailed)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(UpdateProcedureRoute, payload);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(validationFailed ? "need validation error" : TestError.Default.Name, content);
    }

    [Theory]
    [MemberData(nameof(FailedSteps))]
    public async Task MinimalApi_StepFailed_StepResponsePassedThroughAsync(UpdatePayload payload, bool validationFailed)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/cqrs"));

        // Act
        var response = await client.PostAsJsonAsync(UpdateProcedureRoute, payload);
        var content = await response.Content.ReadFromJsonAsync<CommandResponse<string, TestError>>();

        // Assert — the body is the response of the failed command itself, not the procedure's.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(content);
        Assert.False(content.IsSuccess());
        Assert.Equal(validationFailed == false, content.ErrorCode is not null);
        Assert.Equal(validationFailed, content.IsValidationError);
    }

    [Fact]
    public async Task MinimalApi_StepValidationFailed_ValidationErrorsPassedThroughAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/cqrs"));

        // Act
        var response = await client.PostAsJsonAsync(UpdateProcedureRoute, new UpdatePayload(NeedValidationError: true));
        var content = await response.Content.ReadFromJsonAsync<CommandResponse<string, TestError>>();

        // Assert
        var error = Assert.Single(content!.ValidationErrors);
        Assert.Equal(nameof(UpdateCommand.NeedValidationError), error.ParameterName);
    }

    [Theory]
    [MemberData(nameof(FailedSteps))]
    public async Task MinimalApi_StepFailed_ProblemDetailsAsync(UpdatePayload payload, bool validationFailed)
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>().WithWebHostBuilder(
            w => w.ConfigureTestServices(s => s.AddCqrs(typeof(GetStringQuery).Assembly).UseProblemDetails()));

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(UpdateProcedureRoute, payload);
        var content = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(content);
        if (validationFailed)
        {
            // validation errors are grouped by parameter name
            Assert.NotEmpty(content.Errors);
        }
        else
        {
            Assert.Equal(TestError.Default.Name, content.Detail);
        }
    }

    [Fact]
    public async Task MinimalApi_StepFailed_CustomMapperReceivesStepResponseAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>().WithWebHostBuilder(
            w => w.ConfigureTestServices(
                s => s.AddCqrs(typeof(GetStringQuery).Assembly)
                    .UseCustomCommandErrorResponseMapper(
                        (response, _) => response is CommandResponse<string, TestError>
                            ? Results.UnprocessableEntity()
                            : Results.BadRequest())));

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(
            UpdateProcedureRoute,
            new UpdatePayload(NeedExecutionError: true));

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Mvc_SuccessWithoutView_NoContentAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().PostAsJsonAsync(
            MvcCreateProcedureRoute,
            new CreateStringProcedure(false, "data"));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Mvc_SuccessWithView_RawResultAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        // like HandleCommandResponse, a string view is written by MVC as plain text
        var response = await builder.CreateClient().PutAsJsonAsync(MvcUpdateProcedureRoute, new UpdatePayload());
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Hello", content);
    }

    [Fact]
    public async Task Mvc_SuccessWithView_CqrsV2_ProcedureResponseAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/cqrs"));
        client.DefaultRequestHeaders.AppendCurrentCqrsVersion();

        // Act
        var response = await client.PutAsJsonAsync(MvcUpdateProcedureRoute, new UpdatePayload());
        var content = await response.Content.ReadFromJsonAsync<ProcedureResponse<string>>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CqrsVersion() > 1);
        Assert.NotNull(content);
        Assert.True(content.IsSuccess());
        Assert.Equal("Hello", content.Response);
    }

    [Fact]
    public async Task Mvc_StepExecutionFailed_TextAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();

        // Act
        var response = await builder.CreateClient().PutAsJsonAsync(
            MvcUpdateProcedureRoute,
            new UpdatePayload(NeedExecutionError: true));
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(TestError.Default.Name, content);
    }

    [Fact]
    public async Task Mvc_StepExecutionFailed_StepResponsePassedThroughAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/cqrs"));

        // Act
        var response = await client.PutAsJsonAsync(
            MvcUpdateProcedureRoute,
            new UpdatePayload(NeedExecutionError: true));
        var content = await response.Content.ReadFromJsonAsync<CommandResponse<string, TestError>>();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(content);
        Assert.False(content.IsSuccess());
        Assert.Equal(TestError.Default, content.ErrorCode);
    }
}
