using ModelContextProtocol.Server;

namespace Cnblogs.Architecture.Ddd.Cqrs.Mcp;

/// <summary>
///     A named group of MCP tools, created via <c>MapMcpToolGroup(...)</c>. Tool names inside the group are prefixed with
///     <c>"{group name}_"</c> (for example <c>articles_get</c>), following the MCP convention for multi-domain servers. Use
///     groups to keep the tool list organized when many domains are exposed from one server; use separate
///     <c>MapMcp()</c> endpoints (with the MCP SDK's per-session tool filtering) when different clients must see different
///     tool sets.
/// </summary>
public sealed class CqrsMcpToolGroup
{
    internal CqrsMcpToolGroup(string prefix, CqrsMcpToolCollection tools, IServiceProvider applicationServices)
    {
        Prefix = prefix;
        Tools = tools;
        ApplicationServices = applicationServices;
    }

    private string Prefix { get; }

    private CqrsMcpToolCollection Tools { get; }

    private IServiceProvider ApplicationServices { get; }

    /// <summary>
    ///     Exposes the record-bound tool <typeparamref name="TRequest" /> under the group, named
    ///     <c>"{Prefix}_{name}"</c>. The tool's schema is flattened from the request record's constructor parameters;
    ///     CQRS infrastructure parameters are hidden. See the record overload of <c>MapMcpTool</c> for details.
    /// </summary>
    /// <typeparam name="TRequest">The Command/Query type, or a Procedure/Composition.</typeparam>
    /// <param name="name">The tool name inside the group.</param>
    /// <param name="description">The tool description shown to the model.</param>
    /// <param name="configure">Optional fine-tuning of the tool (title, hints, metadata).</param>
    public void MapMcpTool<TRequest>(string name, string? description = null, Action<McpServerToolCreateOptions>? configure = null)
        => CqrsMcpEndpointExtensions.AddRecordTool<TRequest>(Tools, GetFullName(name), description, configure);

    /// <summary>
    ///     Exposes <paramref name="factory" /> as a tool under the group, named <c>"{Prefix}_{name}"</c>. The delegate
    ///     builds the Command/Query from model-supplied arguments, with any number of parameters; the request type is
    ///     resolved from the return type of <paramref name="factory" /> when the tool is registered.
    ///     <see cref="System.Security.Claims.ClaimsPrincipal" />, the MCP request context types, <c>CancellationToken</c>
    ///     and DI-registered service parameters are injected by the framework and hidden from the schema. See
    ///     <c>MapMcpTool</c> on the endpoint route builder for details.
    /// </summary>
    /// <param name="name">The tool name inside the group.</param>
    /// <param name="factory">Builds the request from tool arguments.</param>
    /// <param name="description">The tool description shown to the model.</param>
    /// <param name="configure">Optional fine-tuning of the tool (title, hints, metadata).</param>
    /// <exception cref="ArgumentException"><paramref name="factory" /> does not return a Command/Query/Procedure/Composition.</exception>
    /// <exception cref="InvalidOperationException">A tool with the same name is already registered.</exception>
    public void MapMcpTool(
        string name,
        Delegate factory,
        string? description = null,
        Action<McpServerToolCreateOptions>? configure = null)
        => AddDelegateTool(name, description, configure, factory);

    private void AddDelegateTool(
        string name,
        string? description,
        Action<McpServerToolCreateOptions>? configure,
        Delegate factory)
        => CqrsMcpEndpointExtensions.AddDelegateTool(Tools, ApplicationServices, GetFullName(name), description, configure, factory);

    private string GetFullName(string name) => $"{Prefix}_{name}";
}
