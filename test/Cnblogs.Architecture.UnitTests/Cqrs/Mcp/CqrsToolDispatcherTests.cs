using System.Text.Json.Nodes;

using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Cqrs.Mcp;
using Cnblogs.Architecture.UnitTests.Cqrs.AgentFramework;

using MediatR;

using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Mcp;

public class CqrsToolDispatcherTests
{
    [Fact]
    public async Task DispatchAsync_ReturnsQueryResultAsIsAsync()
    {
        // Arrange
        object? sent = null;
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                sent = callInfo.Args()[0];
                return Task.FromResult<object?>("the view");
            });
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpGetThingQuery(1), provider, CancellationToken.None);

        // Assert
        Assert.Equal("the view", result);
        var query = Assert.IsType<McpGetThingQuery>(sent);
        Assert.Equal(1, query.Id);
    }

    [Fact]
    public async Task DispatchAsync_ReturnsOkForSuccessfulCommandAsync()
    {
        // Arrange
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(CommandResponse<AgentTestError>.Success()));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpCreateThingCommand("t"), provider, CancellationToken.None);

        // Assert
        Assert.Equal("ok", result);
    }

    [Fact]
    public async Task DispatchAsync_ReturnsViewForSuccessfulCommandWithResultAsync()
    {
        // Arrange
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(CommandResponse<string, AgentTestError>.Success("created")));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpCreateThingCommand("t"), provider, CancellationToken.None);

        // Assert
        Assert.Equal("created", result);
    }

    [Fact]
    public async Task DispatchAsync_ProcedureSuccess_ReturnsViewAsync()
    {
        // Arrange
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(ProcedureResponse<string>.Success("updated")));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(
            new McpUpdateThingProcedure(1),
            provider,
            CancellationToken.None);

        // Assert
        Assert.Equal("updated", result);
    }

    [Fact]
    public async Task DispatchAsync_ProcedureFailedStep_ReturnsStepErrorAsync()
    {
        // Arrange
        var validationErrors = new ValidationErrors { new("Id is required", nameof(McpUpdateThingProcedure.Id)) };
        var failedStep = new CommandResponse<string, AgentTestError>
        {
            IsValidationError = true,
            ErrorMessage = "Validation failed",
            ValidationErrors = validationErrors,
        };
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(ProcedureResponse<string>.Fail(failedStep, "UpdateThingCommand")));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(
            new McpUpdateThingProcedure(0),
            provider,
            CancellationToken.None);

        // Assert — the failed step is reported, not the procedure's own (empty) error state.
        var json = GetErrorJson(result);
        Assert.Equal("validation", json["error"]!.GetValue<string>());
        Assert.Equal("Validation failed", json["message"]!.GetValue<string>());
        Assert.Equal("Id is required", json["fields"]!["Id"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task DispatchAsync_CommandFailedWithErrorCode_ReturnsErrorResultAsync()
    {
        // Arrange
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(CommandResponse<AgentTestError>.Fail(AgentTestError.Default)));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpCreateThingCommand("t"), provider, CancellationToken.None);

        // Assert
        var json = GetErrorJson(result);
        Assert.Equal("DefaultError", json["error"]!.GetValue<string>());
        Assert.Equal("DefaultError", json["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task DispatchAsync_CommandFailedToAcquireLock_ReturnsErrorResultAsync()
    {
        // Arrange
        var response = new CommandResponse<AgentTestError> { IsConcurrentError = true, LockAcquired = false };
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(response));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpCreateThingCommand("t"), provider, CancellationToken.None);

        // Assert
        var json = GetErrorJson(result);
        Assert.Equal("concurrent", json["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task DispatchAsync_RequestFailedValidation_ReturnsErrorResultAsync()
    {
        // Arrange
        var exception = new RequestValidationException(new ValidationErrors { new("Id must be positive", "Id") });
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<object?>(exception));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpGetThingQuery(0), provider, CancellationToken.None);

        // Assert — the query validated itself, its response can not carry the errors.
        var json = GetErrorJson(result);
        Assert.Equal("validation", json["error"]!.GetValue<string>());
        Assert.Equal("Id must be positive", json["message"]!.GetValue<string>());
        Assert.Equal("Id must be positive", json["fields"]!["Id"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task DispatchAsync_ReturnsStructuredValidationErrorsAsync()
    {
        // Arrange
        var validationErrors = new ValidationErrors { new("Title is required", nameof(McpCreateThingCommand.Title)) };
        var response = new CommandResponse<AgentTestError>
        {
            IsValidationError = true,
            ErrorMessage = "Validation failed",
            ValidationErrors = validationErrors,
        };
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(response));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpCreateThingCommand(string.Empty), provider, CancellationToken.None);

        // Assert
        var json = GetErrorJson(result);
        Assert.Equal("validation", json["error"]!.GetValue<string>());
        Assert.Equal("Validation failed", json["message"]!.GetValue<string>());
        Assert.Equal("Title is required", json["fields"]!["Title"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task DispatchAsync_ReturnsNotFoundForNullResponseAsync()
    {
        // Arrange
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<object?>(null));
        var provider = BuildProvider(mediator);

        // Act
        var result = await CqrsToolDispatcher.DispatchAsync(new McpGetThingQuery(1), provider, CancellationToken.None);

        // Assert
        Assert.Equal("not found", result);
    }

    private static IServiceProvider BuildProvider(IMediator mediator)
        => new ServiceCollection().AddScoped(_ => mediator).BuildServiceProvider();

    /// <summary>
    ///     Asserts the result is a tool result carrying <c>isError: true</c>, and parses the error JSON in its content.
    /// </summary>
    private static JsonObject GetErrorJson(object? result)
    {
        var errorResult = Assert.IsType<CallToolResult>(result);
        Assert.True(errorResult.IsError);
        return JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(errorResult.Content)).Text)!.AsObject();
    }
}
