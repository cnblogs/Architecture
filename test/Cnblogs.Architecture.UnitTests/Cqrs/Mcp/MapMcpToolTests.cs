using System.ComponentModel;
using System.Security.Claims;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Cqrs.Mcp;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.UnitTests.Cqrs.AgentFramework;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Mcp;

#pragma warning disable SA1649
public record McpGetThingQuery(int Id) : IQuery<string>;

public record McpCreateThingCommand(string Title, bool ValidateOnly = false) : ICommand<AgentTestError>;

public record McpListThingsQuery(PagingParams? PagingParams, string? OrderByString) : IPageableQuery<string>;

public record McpCursorListThingsQuery(int? Limit = null, string? Cursor = null) : ICursorPagedQuery<string>;

public record McpCursorListThingsComposition(int? Limit = null, string? Cursor = null) : ICursorPagedComposition<string>;

public record McpUpdateThingProcedure(int Id, bool ValidateOnly = false) : IProcedure<string>;

public record McpGetThingComposition(int Id) : IComposition<string>;

/// <summary>Six-argument query, used to exercise the delegate overload that has no parameter limit.</summary>
public record McpSearchThingsQuery(int? AuthorId, string? Keyword, DateTimeOffset? From, DateTimeOffset? To, int PageIndex, int PageSize)
    : IQuery<string>;

/// <summary>Six-argument command, the <c>UserId</c> argument carries the current user id.</summary>
public record McpEditThingCommand(
    int Id,
    string Title,
    bool Enabled,
    int Count,
    string? UserId,
    bool ValidateOnly = false) : ICommand<AgentTestError>;

/// <summary>DI-registered service injected into tool factories in the tests below.</summary>
public record McpTenantContext(string TenantId);

/// <summary>Payload with documented properties, supplied as one object argument.</summary>
public record McpDocumentedPayload(
    [property: Description("The body of the thing.")] string Body,
    [property: Description("The tags of the thing.")] string[] Tags);

/// <summary>Query an article with documented parameters.</summary>
/// <param name="Id">The id of the article.</param>
/// <param name="IncludeBody">Whether to include the body.</param>
public record McpDocumentedQuery(int Id, bool IncludeBody) : IQuery<string>;
#pragma warning restore SA1649

public class MapMcpToolTests
{
    [Fact]
    public void MapMcpTool_DelegateQuery_RegistersNameDescriptionAndReadOnlyAnnotation()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool("get_thing", (int id) => new McpGetThingQuery(id), "Get a thing by id.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.Equal("get_thing", tool.ProtocolTool.Name);
        Assert.Equal("Get a thing by id.", tool.ProtocolTool.Description);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.Contains(SchemaProperties(tool), n => n == "id");
    }

    [Fact]
    public void MapMcpTool_DelegateCommand_HasNoReadOnlyAnnotation()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool("create_thing", (string title) => new McpCreateThingCommand(title), "Create a thing.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint ?? false);
    }

    [Fact]
    public void MapMcpTool_DelegateWithClaimsPrincipal_HidesInjectedParameterFromSchema()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool(
            "create_for_user",
            (ClaimsPrincipal _, string title) => new McpCreateThingCommand(title),
            "Create a thing for the current user.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        var properties = SchemaProperties(tool);
        Assert.Contains(properties, n => n == "title");
        Assert.DoesNotContain(properties, n => n == "user");
    }

    [Fact]
    public void MapMcpTool_RecordCommand_FlattensSchemaAndHidesInfrastructureParameters()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool<McpCreateThingCommand>("create_thing", "Create a thing.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        var properties = SchemaProperties(tool);
        Assert.Contains(properties, n => n == "title");
        Assert.DoesNotContain(properties, n => n == "validateOnly");
    }

    [Fact]
    public void MapMcpTool_RecordPageableQuery_FlattensPagingParameters()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool<McpListThingsQuery>("list_things", "List things.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        var properties = SchemaProperties(tool);
        Assert.Contains(properties, n => n == "pageIndex");
        Assert.Contains(properties, n => n == "pageSize");
        Assert.DoesNotContain(properties, n => n == "pagingParams");
        Assert.DoesNotContain(properties, n => n == "orderByString");
    }

    [Fact]
    public void MapMcpTool_RecordCursorPagedQuery_ExposesOptionalCursorAndLimit()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool<McpCursorListThingsQuery>("list_things_by_cursor", "List things by cursor.");

        // Assert — MCP has a single cursor parameter and leaves the page size to the server, so limit is optional and
        // defaults to the cap.
        var tool = Assert.Single(tools.Tools);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        var inputSchema = tool.ProtocolTool.InputSchema;
        var properties = inputSchema.GetProperty("properties");
        Assert.Equal(
            ["cursor", "limit"],
            properties.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(
            "The cursor returned as nextCursor or prevCursor by a previous call, omit it to start from the first page.",
            properties.GetProperty("cursor").GetProperty("description").GetString());
        Assert.Equal(
            CqrsToolRequestBinder<McpCursorListThingsQuery>.MaxPageSize,
            properties.GetProperty("limit").GetProperty("default").GetInt32());
        Assert.False(inputSchema.TryGetProperty("required", out var required) && required.EnumerateArray().Any());
    }

    [Fact]
    public void MapMcpTool_RecordCursorPagedComposition_ExposesOptionalCursorAndLimit()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool<McpCursorListThingsComposition>("list_things_by_cursor", "List things by cursor.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        var properties = tool.ProtocolTool.InputSchema.GetProperty("properties");
        Assert.Equal(
            ["cursor", "limit"],
            properties.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void MapMcpTool_RecordProcedure_HasNoReadOnlyAnnotationAndHidesValidateOnly()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool<McpUpdateThingProcedure>("update_thing", "Update a thing.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint ?? false);
        var properties = SchemaProperties(tool);
        Assert.Contains(properties, n => n == "id");
        Assert.DoesNotContain(properties, n => n == "validateOnly");
    }

    [Fact]
    public void MapMcpTool_Composition_HasReadOnlyAnnotation()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool<McpGetThingComposition>("get_thing_composed", "Get a thing from several sources.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
    }

    [Fact]
    public void MapMcpTool_DelegateWithMoreThanFourParameters_RegistersSchemaAndReadOnlyAnnotation()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act — the delegate may have any number of parameters.
        app.MapMcpTool(
            "search_things",
            (int? authorId, string? keyword, DateTimeOffset? from, DateTimeOffset? to, int pageIndex, int pageSize)
                => new McpSearchThingsQuery(authorId, keyword, from, to, pageIndex, pageSize),
            "Search things.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.Equal("search_things", tool.ProtocolTool.Name);
        Assert.Equal("Search things.", tool.ProtocolTool.Description);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.Equal(
            ["authorId", "keyword", "from", "to", "pageIndex", "pageSize"],
            SchemaProperties(tool));
    }

    [Fact]
    public void MapMcpTool_AsyncDelegate_ResolvesRequestTypeFromTaskResult()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool(
            "get_thing_later",
            async (int id) =>
            {
                await Task.Yield();
                return new McpGetThingQuery(id);
            },
            "Get a thing.");

        // Assert — the read-only hint comes from the awaited query, not from Task<T>.
        var tool = Assert.Single(tools.Tools);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.Contains(SchemaProperties(tool), n => n == "id");
    }

    [Fact]
    public void MapMcpTool_DelegateNotReturningRequest_ThrowsArgumentException()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        var act = () => app.MapMcpTool("not_a_tool", (int a, int b, int c, int d, int e) => a + b + c + d + e, "Returns a number.");

        // Assert
        Assert.Throws<ArgumentException>(act);
        Assert.Empty(tools.Tools);
    }

    [Fact]
    public void MapMcpToolGroup_DelegateWithMoreThanFourParameters_PrefixesNameAndHidesInjectedParameter()
    {
        // Arrange
        var (app, tools) = BuildApp();
        var group = app.MapMcpToolGroup("things");

        // Act
        group.MapMcpTool(
            "edit",
            (int id, string title, bool enabled, int count, ClaimsPrincipal user)
                => new McpEditThingCommand(id, title, enabled, count, user.Identity?.Name),
            "Edit a thing.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.Equal("things_edit", tool.ProtocolTool.Name);
        Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint ?? false);
        Assert.Equal(["id", "title", "enabled", "count"], SchemaProperties(tool));
    }

    [Fact]
    public void MapMcpTool_DelegateWithDiRegisteredServiceParameter_HidesItFromSchema()
    {
        // Arrange — the record takes a string the container cannot resolve on its own, so it is registered through a factory:
        // only then the registration is valid under the Development environment, where the container validates on build.
        var (app, tools) = BuildApp(services => services.AddScoped(_ => new McpTenantContext("tenant-from-di")));

        // Act
        app.MapMcpTool(
            "edit_thing",
            (int id, McpTenantContext tenant, string title, bool enabled, int count)
                => new McpEditThingCommand(id, title, enabled, count, tenant.TenantId),
            "Edit a thing.");

        // Assert — the DI-registered service is injected, the tool only asks the model for real arguments.
        var tool = Assert.Single(tools.Tools);
        Assert.Equal(["id", "title", "enabled", "count"], SchemaProperties(tool));
    }

    [Fact]
    public void MapMcpTool_McpContextParameters_AreHiddenFromSchema()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act — the MCP SDK provides these per request, the model must not be asked for them.
        app.MapMcpTool("progress", (int id, IProgress<ProgressNotificationValue> _) => new McpGetThingQuery(id), "p");
        app.MapMcpTool("request", (int id, RequestContext<CallToolRequestParams> _) => new McpGetThingQuery(id), "p");
        app.MapMcpTool("server", (int id, McpServer _) => new McpGetThingQuery(id), "p");

        // Assert
        Assert.Equal(3, tools.Tools.Count);
        Assert.All(tools.Tools, tool => Assert.Equal(["id"], SchemaProperties(tool)));
    }

    [Fact]
    public void MapMcpTool_Configure_CanOverrideToolMetadata()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool<McpGetThingQuery>(
            "get_thing",
            "Get a thing.",
            o => o.Title = "Get thing");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.Equal("Get thing", tool.ProtocolTool.Title);
    }

    [Fact]
    public void MapMcpToolGroup_PrefixesToolNames()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        var group = app.MapMcpToolGroup("things");
        group.MapMcpTool("get", (int id) => new McpGetThingQuery(id), "Get a thing.");
        group.MapMcpTool<McpCreateThingCommand>("create", "Create a thing.");

        // Assert
        Assert.Equal(
            ["things_create", "things_get"],
            tools.Tools.Select(t => t.ProtocolTool.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void MapMcpTool_LambdaParameterDescription_FlowsIntoSchema()
    {
        // Arrange — lambda parameter attributes (C# 10+, the same mechanism minimal APIs use) describe tool arguments.
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool(
            "get_thing",
            ([Description("The id of the thing.")] int id) => new McpGetThingQuery(id),
            "Get a thing.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        var description = tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("id")
            .GetProperty("description").GetString();
        Assert.Equal("The id of the thing.", description);
    }

    [Fact]
    public void MapMcpTool_DelegateWithMoreThanFourParameters_LambdaParameterDescriptionFlowsIntoSchema()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act — with an injected parameter among the documented ones.
        app.MapMcpTool(
            "edit_thing",
            (
                [Description("The id of the thing.")] int id,
                [Description("The new title.")] string title,
                bool enabled,
                [Description("How many copies to make.")] int count,
                ClaimsPrincipal user)
                => new McpEditThingCommand(id, title, enabled, count, user.Identity?.Name),
            "Edit a thing.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        var properties = tool.ProtocolTool.InputSchema.GetProperty("properties");
        Assert.Equal("The id of the thing.", properties.GetProperty("id").GetProperty("description").GetString());
        Assert.Equal("The new title.", properties.GetProperty("title").GetProperty("description").GetString());
        Assert.Equal("How many copies to make.", properties.GetProperty("count").GetProperty("description").GetString());
        Assert.False(properties.GetProperty("enabled").TryGetProperty("description", out _));
        Assert.False(properties.TryGetProperty("user", out _));
    }

    [Fact]
    public void MapMcpTool_DelegateWithComplexParameter_DescriptionOnParameterAndItsPropertiesFlowsIntoSchema()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act
        app.MapMcpTool(
            "create_thing",
            ([Description("The content of the thing.")] McpDocumentedPayload payload)
                => new McpCreateThingCommand(payload.Body),
            "Create a thing.");

        // Assert
        var tool = Assert.Single(tools.Tools);
        var payload = tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("payload");
        Assert.Equal("The content of the thing.", payload.GetProperty("description").GetString());
        var payloadProperties = payload.GetProperty("properties");
        Assert.Equal("The body of the thing.", payloadProperties.GetProperty("body").GetProperty("description").GetString());
        Assert.Equal("The tags of the thing.", payloadProperties.GetProperty("tags").GetProperty("description").GetString());
    }

    [Fact]
    public void MapMcpTool_Record_UsesXmlDocParameterDescriptionsAndSummaryFallback()
    {
        // Arrange
        var (app, tools) = BuildApp();

        // Act — no description provided; the XML doc <summary> becomes the tool description.
        app.MapMcpTool<McpDocumentedQuery>("get_documented");

        // Assert
        var tool = Assert.Single(tools.Tools);
        Assert.Equal("Query an article with documented parameters.", tool.ProtocolTool.Description);
        var properties = tool.ProtocolTool.InputSchema.GetProperty("properties");
        Assert.Equal("The id of the article.", properties.GetProperty("id").GetProperty("description").GetString());
        Assert.Equal("Whether to include the body.", properties.GetProperty("includeBody").GetProperty("description").GetString());
    }

    [Fact]
    public void MapMcpTool_DuplicateName_Throws()
    {
        // Arrange
        var (app, _) = BuildApp();
        app.MapMcpTool("get_thing", (int id) => new McpGetThingQuery(id), "Get a thing.");

        // Act
        var act = () => app.MapMcpTool("get_thing", (int id) => new McpGetThingQuery(id), "Get a thing.");

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }

    private static (WebApplication App, CqrsMcpToolCollection Tools) BuildApp(Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder();
        configureServices?.Invoke(builder.Services);
        // The same wiring AddMcp() does: the collection is given the service collection to tell DI services from tool arguments.
        builder.Services.AddSingleton(_ => new CqrsMcpToolCollection(builder.Services));
        var app = builder.Build();
        return (app, app.Services.GetRequiredService<CqrsMcpToolCollection>());
    }

    private static string[] SchemaProperties(McpServerTool tool)
    {
        var schema = tool.ProtocolTool.InputSchema;
        return schema.TryGetProperty("properties", out var properties) is false
            ? []
            : properties.EnumerateObject().Select(p => p.Name).ToArray();
    }
}
