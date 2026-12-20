using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     The query executor, auto send query to <see cref="IMediator"/>.
/// </summary>
public class QueryEndpointHandler(IMediator mediator, IOptions<CqrsHttpOptions> cqrsHttpOptions) : IEndpointFilter
{
    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var query = await next(context);
        if (query is null)
        {
            return query;
        }

        if (query is not IBaseRequest)
        {
            return query;
        }

        object? response;
        try
        {
            response = await mediator.Send(query);
        }
        catch (RequestValidationException e)
        {
            // The request validated itself and its response can not carry the errors, report them like a command's.
            return CommandEndpointHandler.HandleErrorCommandResponse(
                cqrsHttpOptions.Value,
                e.Response,
                context.HttpContext);
        }

        return response == null
            ? Results.NotFound()
            : Results.Json(response, cqrsHttpOptions.Value.DefaultJsonSerializerOptions);
    }
}
