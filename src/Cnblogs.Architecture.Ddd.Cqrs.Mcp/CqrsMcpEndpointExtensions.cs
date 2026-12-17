using MediatR;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Cnblogs.Architecture.Ddd.Cqrs.Mcp;

/// <summary>
///     <see cref="IEndpointRouteBuilder" /> extensions that register CQRS Commands, Queries and web layer Procedures and
///     Compositions as MCP tools, in the same delegate-first style as <c>MapCommand</c>/<c>MapQuery</c>. Requires
///     <c>AddCqrs(...).AddMcp()</c>; serve the tools with <c>MapMcp("/mcp")</c>.
/// </summary>
public static class CqrsMcpEndpointExtensions
{
    /// <summary>
    ///     Exposes <typeparamref name="TRequest" /> as a record-bound MCP tool: the schema is flattened from the request
    ///     record's constructor parameters, and CQRS infrastructure parameters (<c>ValidateOnly</c>, <c>OrderByString</c>,
    ///     <c>PagingParams</c> — paging is flattened to <c>pageIndex</c>/<c>pageSize</c> with the page size capped) are hidden and
    ///     bound server-side. Tool calls dispatch in-process via <c>IMediator</c>. Parameter descriptions and the default tool
    ///     description come from the record's XML doc (<c>&lt;param&gt;</c>/<c>&lt;summary&gt;</c>) when available. When the request
    ///     needs context values (like a user id) or parameter shaping, use the delegate overload instead.
    /// </summary>
    /// <typeparam name="TRequest">The Command/Query type, or a Procedure/Composition.</typeparam>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="name">The tool name, shown to the model.</param>
    /// <param name="description">The tool description, shown to the model.</param>
    /// <param name="configure">Optional fine-tuning of the tool (title, destructive/idempotent hints, metadata).</param>
    /// <exception cref="InvalidOperationException">A tool with the same name is already registered.</exception>
    /// <example>
    ///     app.MapMcpTool&lt;GetArticleQuery&gt;("get_article", "Get an article by id.");
    /// </example>
    public static void MapMcpTool<TRequest>(
        this IEndpointRouteBuilder endpoints,
        string name,
        string? description = null,
        Action<McpServerToolCreateOptions>? configure = null)
        => AddRecordTool<TRequest>(GetTools(endpoints), name, description, configure);

    /// <summary>
    ///     Exposes <paramref name="factory" /> as an MCP tool. The delegate builds the Command/Query from model-supplied
    ///     arguments, with any number of parameters, and dispatches in-process via <c>IMediator</c>; the response is
    ///     marshalled for the model. The Command/Query/Procedure/Composition type is resolved from the return type of
    ///     <paramref name="factory" /> when the tool is registered. Parameters of type
    ///     <see cref="System.Security.Claims.ClaimsPrincipal" /> (the user registered in DI, else the user of the HTTP
    ///     request carrying the call), the MCP request context types (<c>RequestContext&lt;CallToolRequestParams&gt;</c>,
    ///     <c>McpServer</c>, <c>IProgress&lt;ProgressNotificationValue&gt;</c>), <c>CancellationToken</c> and services registered
    ///     in DI are injected by the framework and hidden from the schema — use them to pass <c>HttpContext</c>-derived
    ///     values (user ids, tenants) into the request so the model cannot forge them.
    /// </summary>
    /// <remarks>
    ///     Parameter descriptions, default values and required-ness are derived from the delegate's signature. Every lambda
    ///     parameter needs an explicit type, as with <c>MapCommand</c>/<c>MapQuery</c>. Apply
    ///     <see cref="System.ComponentModel.DescriptionAttribute" /> to lambda parameters (supported since C# 10, the same
    ///     mechanism minimal APIs use for <c>[FromRoute]</c>/<c>[FromBody]</c>) to describe each argument to the model:
    ///     <code>
    ///         app.MapMcpTool(
    ///             "create_article",
    ///             ([Description("The title of the article.")] string title,
    ///              [Description("Whether to only run validation.")] bool validateOnly = false,
    ///              ClaimsPrincipal user)
    ///                 => new CreateArticleCommand(user.GetUserId(), title, validateOnly),
    ///             "Create an article for the current user.");
    ///     </code>
    ///     HTTP-specific binding attributes such as <c>[FromBody]</c> have no effect in the MCP context: a complex
    ///     parameter is one object argument supplied by the model.
    /// </remarks>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="name">The tool name, shown to the model.</param>
    /// <param name="factory">Builds the request from tool arguments. It may be asynchronous.</param>
    /// <param name="description">The tool description, shown to the model.</param>
    /// <param name="configure">Optional fine-tuning of the tool (title, destructive/idempotent hints, metadata).</param>
    /// <exception cref="ArgumentException"><paramref name="factory" /> does not return a Command/Query/Procedure/Composition.</exception>
    /// <exception cref="InvalidOperationException">A tool with the same name is already registered.</exception>
    /// <example>
    ///     app.MapMcpTool(
    ///         "search_articles",
    ///         (int? authorId, string? keyword, int pageIndex, int pageSize, bool includeDrafts)
    ///             => new SearchArticlesQuery(authorId, keyword, new PagingParams(pageIndex, pageSize), includeDrafts),
    ///         "Search articles.");
    /// </example>
    public static void MapMcpTool(
        this IEndpointRouteBuilder endpoints,
        string name,
        Delegate factory,
        string? description = null,
        Action<McpServerToolCreateOptions>? configure = null)
        => AddDelegateTool(GetTools(endpoints), endpoints.ServiceProvider, name, description, configure, factory);

    /// <summary>
    ///     Creates a named group of MCP tools; tool names inside the group are prefixed with <c>"{name}_"</c> (for example
    ///     <c>articles_get</c>), following the MCP convention for multi-domain servers.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="name">The group name, used as the tool-name prefix.</param>
    /// <returns>The group, on which tools are registered with <c>MapMcpTool(...)</c></returns>
    /// <example>
    ///     var articles = app.MapMcpToolGroup("articles");
    ///     articles.MapMcpTool("get", (int id) => new GetArticleQuery(id), "Get an article by id.");
    /// </example>
    public static CqrsMcpToolGroup MapMcpToolGroup(this IEndpointRouteBuilder endpoints, string name)
        => new(name, GetTools(endpoints), endpoints.ServiceProvider);

    internal static void AddRecordTool<TRequest>(
        CqrsMcpToolCollection tools,
        string name,
        string? description,
        Action<McpServerToolCreateOptions>? configure)
    {
        // Fall back to the request record's XML doc summary so one comment serves both HTTP docs and the tool schema.
        var effectiveDescription = description ?? CqrsToolRequestBinder<TRequest>.TypeSummary;
        var options = BuildCreateOptions(typeof(TRequest), name, effectiveDescription, configure);
        tools.Add(McpServerTool.Create(
            new CqrsRecordToolFunction<TRequest>(name, effectiveDescription ?? string.Empty),
            options));
    }

    /// <summary>
    ///     Registers <paramref name="factory" /> as a tool. The request type is resolved from the return type of
    ///     <paramref name="factory" /> (an asynchronous factory returns <c>Task&lt;TRequest&gt;</c>), the same way
    ///     <c>MapQuery</c>/<c>MapCommand</c> resolve the request type of their handlers.
    /// </summary>
    /// <param name="tools">The tool collection to add the tool to.</param>
    /// <param name="applicationServices">The application services, used to tell injected parameters from tool arguments.</param>
    /// <param name="name">The tool name, shown to the model.</param>
    /// <param name="description">The tool description, shown to the model.</param>
    /// <param name="configure">Optional fine-tuning of the tool (title, destructive/idempotent hints, metadata).</param>
    /// <param name="factory">Builds the request from tool arguments.</param>
    /// <exception cref="ArgumentException"><paramref name="factory" /> does not return a Command/Query/Procedure/Composition.</exception>
    /// <exception cref="InvalidOperationException">A tool with the same name is already registered.</exception>
    internal static void AddDelegateTool(
        CqrsMcpToolCollection tools,
        IServiceProvider applicationServices,
        string name,
        string? description,
        Action<McpServerToolCreateOptions>? configure,
        Delegate factory)
    {
        var options = BuildCreateOptions(GetRequestType(factory), name, description, configure);
        var function = new CqrsDelegateToolFunction(factory, name, description ?? string.Empty, CreateServiceDetector(tools, applicationServices));
        tools.Add(McpServerTool.Create(function, options));
    }

    /// <summary>
    ///     Tells DI services from tool arguments for <see cref="CqrsDelegateToolFunction" />: a type registered in the
    ///     application's <see cref="IServiceCollection" />, or reported by containers that still implement
    ///     <see cref="IServiceProviderIsService" />.
    /// </summary>
    private static Func<Type, bool> CreateServiceDetector(CqrsMcpToolCollection tools, IServiceProvider applicationServices)
    {
        var isServiceProvider = applicationServices as IServiceProviderIsService;
        return type => tools.IsService(type) || isServiceProvider?.IsService(type) == true;
    }

    private static Type GetRequestType(Delegate factory)
    {
        var returnType = factory.Method.ReturnType;
        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            returnType = returnType.GenericTypeArguments[0];
        }

        if (typeof(IBaseRequest).IsAssignableFrom(returnType) == false)
        {
            throw new ArgumentException(
                "factory does not return a request, check if the delegate returns a type that implements ICommand<>, IQuery<>, IProcedure or IComposition<>");
        }

        return returnType;
    }

    private static McpServerToolCreateOptions BuildCreateOptions(
        Type requestType,
        string name,
        string? description,
        Action<McpServerToolCreateOptions>? configure)
    {
        var options = new McpServerToolCreateOptions
        {
            Name = name,
            Description = description,
            ReadOnly = CqrsRequestInspector.IsReadonly(requestType)
        };
        configure?.Invoke(options);
        return options;
    }

    private static CqrsMcpToolCollection GetTools(IEndpointRouteBuilder endpoints)
        => endpoints.ServiceProvider.GetRequiredService<CqrsMcpToolCollection>();
}
