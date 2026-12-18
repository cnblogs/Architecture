using System.Text.Json;
using Cnblogs.Architecture.Ddd.Cqrs.Mcp;

using Microsoft.Extensions.AI;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Mcp;

public class CqrsToolRequestBinderTests
{
    [Fact]
    public void Bind_MapsArgumentsToRecordProperties()
    {
        // Arrange
        var arguments = new AIFunctionArguments { ["title"] = "hello" };

        // Act
        var request = CqrsToolRequestBinder<McpCreateThingCommand>.Bind(arguments);

        // Assert
        Assert.Equal("hello", request.Title);
        Assert.False(request.ValidateOnly);
    }

    [Fact]
    public void Bind_IgnoresInfrastructureArgumentsFromTheModel()
    {
        // Arrange — the model tries to set ValidateOnly/ordering; both are hidden and server-bound.
        var arguments = new AIFunctionArguments { ["title"] = "hello", ["validateOnly"] = true };

        // Act
        var request = CqrsToolRequestBinder<McpCreateThingCommand>.Bind(arguments);

        // Assert
        Assert.False(request.ValidateOnly);
    }

    [Fact]
    public void Bind_FlattensAndClampsPagingParameters()
    {
        // Arrange
        var arguments = new AIFunctionArguments { ["pageIndex"] = 0, ["pageSize"] = 999 };

        // Act
        var request = CqrsToolRequestBinder<McpListThingsQuery>.Bind(arguments);

        // Assert
        Assert.NotNull(request.PagingParams);
        Assert.Equal(1, request.PagingParams.PageIndex);
        Assert.Equal(CqrsToolRequestBinder<McpListThingsQuery>.MaxPageSize, request.PagingParams.PageSize);
    }

    [Fact]
    public void Bind_DefaultsPagingWhenModelOmitsIt()
    {
        // Arrange
        var arguments = new AIFunctionArguments();

        // Act
        var request = CqrsToolRequestBinder<McpListThingsQuery>.Bind(arguments);

        // Assert
        Assert.NotNull(request.PagingParams);
        Assert.Equal(1, request.PagingParams.PageIndex);
        Assert.Equal(CqrsToolRequestBinder<McpListThingsQuery>.MaxPageSize, request.PagingParams.PageSize);
    }

    [Fact]
    public void Bind_CursorPagedComposition_ClampsLimitAndKeepsCursor()
    {
        // Arrange — a previous-page cursor is passed back unchanged.
        var arguments = new AIFunctionArguments { ["cursor"] = "-5", ["limit"] = 999 };

        // Act
        var request = CqrsToolRequestBinder<McpCursorListThingsComposition>.Bind(arguments);

        // Assert
        Assert.Equal("-5", request.Cursor);
        Assert.Equal(CqrsToolRequestBinder<McpCursorListThingsComposition>.MaxPageSize, request.Limit);
    }

    [Fact]
    public void Bind_CursorPagedQuery_ClampsLimitAndKeepsCursor()
    {
        // Arrange
        var arguments = new AIFunctionArguments { ["cursor"] = "abc", ["limit"] = 999 };

        // Act
        var request = CqrsToolRequestBinder<McpCursorListThingsQuery>.Bind(arguments);

        // Assert
        Assert.Equal("abc", request.Cursor);
        Assert.Equal(CqrsToolRequestBinder<McpCursorListThingsQuery>.MaxPageSize, request.Limit);
    }

    [Fact]
    public void Bind_CursorPagedQuery_WhenModelOmitsLimit_PageSizeIsDecidedByServer()
    {
        // Arrange
        var arguments = new AIFunctionArguments();

        // Act
        var request = CqrsToolRequestBinder<McpCursorListThingsQuery>.Bind(arguments);

        // Assert — the limit is optional in MCP, the server picks the page size instead of returning everything.
        Assert.Null(request.Cursor);
        Assert.Equal(CqrsToolRequestBinder<McpCursorListThingsQuery>.MaxPageSize, request.Limit);
    }

    [Fact]
    public void Bind_CursorPagedQuery_NumericCursor_KeptAsString()
    {
        // Arrange — a plain cursor is often the key's value itself, which the model may send as a JSON number.
        var arguments = new AIFunctionArguments { ["cursor"] = JsonSerializer.SerializeToElement(15) };

        // Act
        var request = CqrsToolRequestBinder<McpCursorListThingsQuery>.Bind(arguments);

        // Assert
        Assert.Equal("15", request.Cursor);
    }
}
