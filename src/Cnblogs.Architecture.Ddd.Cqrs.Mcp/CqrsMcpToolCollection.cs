using System.Collections.Concurrent;

using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Cnblogs.Architecture.Ddd.Cqrs.Mcp;

/// <summary>
///     The runtime registry of MCP tools registered via <c>MapMcpTool(...)</c>. Tools are added during endpoint mapping
///     (before the first MCP request) and served by the MCP server from every session. Register tools before the
///     application starts handling requests.
/// </summary>
public sealed class CqrsMcpToolCollection
{
    private readonly ConcurrentDictionary<string, McpServerTool> _tools = new(StringComparer.Ordinal);
    private readonly IServiceCollection? _serviceCollection;

    /// <summary>
    ///     Creates an empty tool collection. It cannot tell which types are registered in dependency injection, so use
    ///     <c>AddCqrs(...).AddMcp()</c> to register the collection instead.
    /// </summary>
    public CqrsMcpToolCollection()
    {
    }

    /// <summary>
    ///     Creates an empty tool collection that knows the services registered in <paramref name="serviceCollection" />.
    /// </summary>
    /// <param name="serviceCollection">The collection the application's service provider is built from.</param>
    internal CqrsMcpToolCollection(IServiceCollection serviceCollection)
    {
        _serviceCollection = serviceCollection;
    }

    /// <summary>
    ///     The registered tools, keyed by tool name.
    /// </summary>
    public IReadOnlyList<McpServerTool> Tools => [.. _tools.Values];

    /// <summary>
    ///     Adds a tool to the collection.
    /// </summary>
    /// <param name="tool">The tool to add.</param>
    /// <exception cref="InvalidOperationException">A tool with the same name is already registered.</exception>
    public void Add(McpServerTool tool)
    {
        if (_tools.TryAdd(tool.ProtocolTool.Name, tool) == false)
        {
            throw new InvalidOperationException(
                $"Duplicate MCP tool name '{tool.ProtocolTool.Name}'. Use a different tool or group name.");
        }
    }

    /// <summary>
    ///     Whether <paramref name="type" /> is registered in dependency injection without a service key, so a tool factory
    ///     parameter of that type is injected from the request's service provider instead of being asked from the model.
    /// </summary>
    /// <remarks>
    ///     The service provider built by <c>Microsoft.Extensions.DependencyInjection</c> does not implement
    ///     <see cref="IServiceProviderIsService" />, so registrations are read from the
    ///     <see cref="IServiceCollection" /> the provider was built from.
    /// </remarks>
    /// <param name="type">The type to check.</param>
    public bool IsService(Type type)
    {
        if (type == typeof(IServiceProvider) || type == typeof(IServiceScopeFactory))
        {
            return true;
        }

        if (_serviceCollection is null)
        {
            return false;
        }

        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : null;
        foreach (var descriptor in _serviceCollection)
        {
            if (descriptor.ServiceKey is not null)
            {
                continue;
            }

            if (descriptor.ServiceType == type || (definition is not null && descriptor.ServiceType == definition))
            {
                return true;
            }
        }

        return false;
    }
}
