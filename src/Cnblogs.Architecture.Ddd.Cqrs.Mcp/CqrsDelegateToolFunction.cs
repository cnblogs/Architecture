using System.Reflection;
using System.Security.Claims;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Cnblogs.Architecture.Ddd.Cqrs.Mcp;

/// <summary>
///     An <see cref="AIFunction" /> that wraps the user's request factory delegate (argument binding and schema
///     generation are delegated to <see cref="AIFunctionFactory" />, preserving the factory's parameter names) and
///     dispatches the built request in-process via <c>IMediator</c> using the MCP request's service provider. The request
///     type is resolved from the delegate's return type when the tool is registered, so the delegate may have any
///     signature. <see cref="ClaimsPrincipal" />, the MCP request context types and DI-registered service parameters are
///     injected and hidden from the schema.
/// </summary>
internal sealed class CqrsDelegateToolFunction(
    Delegate factory,
    string name,
    string description,
    Func<Type, bool> isService) : AIFunction
{
    // The MCP SDK registers these as services of each request. A tool the SDK creates from a delegate gets them bound
    // automatically; this prebuilt AIFunction has to hide them from the schema and ask the request's services itself.
    // (CancellationToken needs no handling here, AIFunctionFactory binds it on its own.)
    private static readonly HashSet<Type> McpContextTypes =
    [
        typeof(RequestContext<CallToolRequestParams>),
        typeof(McpServer),
        typeof(IProgress<ProgressNotificationValue>)
    ];

    private readonly AIFunction _inner = AIFunctionFactory.Create(
        factory,
        new AIFunctionFactoryOptions
        {
            Name = name,
            Description = description,
            // Return the request object as-is instead of the default JSON-serialized JsonElement, so it can be dispatched
            // below. An asynchronous factory is awaited by AIFunctionFactory before this is called.
            MarshalResult = static (result, _, _) => new ValueTask<object?>(result),
            ConfigureParameterBinding = parameter => ConfigureParameterBinding(parameter, isService)
        });

    /// <inheritdoc />
    public override string Name => _inner.Name;

    /// <inheritdoc />
    public override string Description => _inner.Description;

    /// <inheritdoc />
    public override JsonElement JsonSchema => _inner.JsonSchema;

    /// <inheritdoc />
    public override JsonSerializerOptions JsonSerializerOptions => _inner.JsonSerializerOptions;

    /// <inheritdoc />
    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var services = arguments.Services
            ?? throw new InvalidOperationException(
                $"{nameof(CqrsDelegateToolFunction)} requires {nameof(AIFunctionArguments.Services)} to be set, "
                + "which the MCP server does automatically for each tool call.");

        var request = await _inner.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
        return await CqrsToolDispatcher.DispatchAsync(request, services, cancellationToken).ConfigureAwait(false);
    }

    private static AIFunctionFactoryOptions.ParameterBindingOptions ConfigureParameterBinding(
        ParameterInfo parameter,
        Func<Type, bool> isService)
    {
        var parameterType = parameter.ParameterType;

        // Neither the MCP SDK nor its HTTP transport provides ClaimsPrincipal: take the one registered in DI, else the
        // user of the HTTP request that carries the tool call.
        if (parameterType == typeof(ClaimsPrincipal))
        {
            return Injected(BindCaller);
        }

        // MCP context types and DI-registered services are resolved from the request's service provider instead of being
        // asked from the model.
        return McpContextTypes.Contains(parameterType) || isService(parameterType)
            ? Injected(arguments => arguments.Services?.GetRequiredService(parameterType))
            : default;
    }

    private static AIFunctionFactoryOptions.ParameterBindingOptions Injected(Func<AIFunctionArguments, object?> bind)
        => new()
        {
            ExcludeFromSchema = true,
            BindParameter = (_, arguments) => bind(arguments)
        };

    private static object BindCaller(AIFunctionArguments arguments)
    {
        var services = arguments.Services;
        return services?.GetService<ClaimsPrincipal>()
               ?? services?.GetService<IHttpContextAccessor>()?.HttpContext?.User
               ?? throw new InvalidOperationException(
                   "The MCP request provides no ClaimsPrincipal. Register one in DI, or call the tool over HTTP where the user of the request is used.");
    }
}
