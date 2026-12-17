using System.Security.Claims;

using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.Mcp;
using Cnblogs.Architecture.UnitTests.Cqrs.AgentFramework;

using MediatR;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Mcp;

public class CqrsDelegateToolFunctionTests
{
    private static readonly ClaimsPrincipal Alice = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")]));

    [Fact]
    public async Task InvokeAsync_DelegateWithMoreThanFourParameters_BindsArgumentsAndInjectsServicesAsync()
    {
        // Arrange
        object? sent = null;
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                sent = callInfo.Args()[0];
                return Task.FromResult<object?>(CommandResponse<AgentTestError>.Success());
            });
        var services = new ServiceCollection();
        services.AddScoped(_ => mediator)
            .AddSingleton(Alice)
            .AddScoped(_ => new McpTenantContext("tenant-1"));
        using var provider = services.BuildServiceProvider();
        using var requestScope = provider.CreateScope();
        Delegate factory = (int id, McpTenantContext tenant, string title, bool enabled, int count, ClaimsPrincipal user)
            => new McpEditThingCommand(
                id,
                title,
                enabled,
                count,
                tenant.TenantId + ":" + user.FindFirstValue(ClaimTypes.NameIdentifier));
        var function = new CqrsDelegateToolFunction(factory, "edit_thing", "Edit a thing.", new CqrsMcpToolCollection(services).IsService);
        var arguments = new AIFunctionArguments { Services = requestScope.ServiceProvider, ["id"] = 1, ["title"] = "t", ["enabled"] = true, ["count"] = 3 };

        // Act
        var result = await function.InvokeAsync(arguments);

        // Assert — the DI-registered service and the user come from the request scope, the rest from the arguments.
        Assert.Equal("ok", result);
        Assert.Equal(new McpEditThingCommand(1, "t", true, 3, "tenant-1:42"), Assert.IsType<McpEditThingCommand>(sent));
        var schema = function.JsonSchema.GetProperty("properties");
        Assert.Equal(["id", "title", "enabled", "count"], schema.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task InvokeAsync_ClaimsPrincipalNotRegistered_UsesTheUserOfTheCurrentHttpRequestAsync()
    {
        // Arrange — what the MCP HTTP transport provides: no ClaimsPrincipal service, but the accessor of the current request.
        object? sent = null;
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                sent = callInfo.Args()[0];
                return Task.FromResult<object?>(CommandResponse<AgentTestError>.Success());
            });
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = Alice } };
        using var provider = new ServiceCollection().AddScoped(_ => mediator).AddSingleton<IHttpContextAccessor>(accessor).BuildServiceProvider();
        Delegate factory = (ClaimsPrincipal user, int id) => new McpEditThingCommand(id, user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous", true, 1, null);
        var function = new CqrsDelegateToolFunction(factory, "edit_thing", "Edit a thing.", new CqrsMcpToolCollection().IsService);

        // Act
        await function.InvokeAsync(new AIFunctionArguments { Services = provider, ["id"] = 7 });

        // Assert
        Assert.Equal(new McpEditThingCommand(7, "42", true, 1, null), Assert.IsType<McpEditThingCommand>(sent));
    }

    [Fact]
    public async Task InvokeAsync_NoClaimsPrincipalAvailable_ThrowsInvalidOperationExceptionAsync()
    {
        // Arrange — neither a registered ClaimsPrincipal nor an HTTP request, as in a stdio hosted server.
        using var provider = new ServiceCollection().BuildServiceProvider();
        Delegate factory = (ClaimsPrincipal _, int id) => new McpGetThingQuery(id);
        var function = new CqrsDelegateToolFunction(factory, "get_thing", "Get a thing.", new CqrsMcpToolCollection().IsService);
        var arguments = new AIFunctionArguments { Services = provider, ["id"] = 1 };

        // Act
        var act = () => function.InvokeAsync(arguments).AsTask();

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
    }

    [Fact]
    public async Task InvokeAsync_AsyncFactory_AwaitsRequestBeforeDispatchAsync()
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
        var services = new ServiceCollection().AddScoped(_ => mediator);
        using var provider = services.BuildServiceProvider();
        Delegate factory = async (int id, string keyword) =>
        {
            await Task.Yield();
            return new McpSearchThingsQuery(id, keyword, null, null, 1, 20);
        };
        var function = new CqrsDelegateToolFunction(factory, "search_things", "Search things.", new CqrsMcpToolCollection(services).IsService);
        var arguments = new AIFunctionArguments { Services = provider, ["id"] = 1, ["keyword"] = "k" };

        // Act
        var result = await function.InvokeAsync(arguments);

        // Assert — the awaited query is dispatched, not the Task returned by the factory.
        Assert.Equal("the view", result);
        Assert.Equal(new McpSearchThingsQuery(1, "k", null, null, 1, 20), Assert.IsType<McpSearchThingsQuery>(sent));
    }
}
