using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     An exception filter that maps the <see cref="RequestValidationException" /> thrown when a Query or Composition
///     that validates itself fails validation to an error response, the way <see cref="ApiControllerBase" /> reports a
///     failed command. Other exceptions are left to the application.
/// </summary>
/// <remarks>
///     <see cref="ApiControllerBase" /> carries it with <c>[TypeFilter&lt;RequestValidationExceptionFilter&gt;]</c>, so
///     its controllers are covered. Apply the attribute to use it on other controllers as well.
/// </remarks>
public sealed class RequestValidationExceptionFilter(IOptions<CqrsHttpOptions> options) : IExceptionFilter
{
    /// <inheritdoc />
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is RequestValidationException exception)
        {
            context.Result = MapToResult(exception.Response, context);
            context.ExceptionHandled = true;
        }
    }

    private IActionResult MapToResult(CommandResponse response, ExceptionContext context)
    {
        var request = context.HttpContext.Request;
        var errorResponseType = options.Value.CommandErrorResponseType;
        if (request.Headers.Accept.Contains("application/cqrs") || request.Headers.CqrsVersion() > 1)
        {
            errorResponseType = ErrorResponseType.Cqrs;
        }

        return errorResponseType switch
        {
            ErrorResponseType.ProblemDetails => MapToValidationProblem(response, context),
            ErrorResponseType.Cqrs => new BadRequestObjectResult(response),
            ErrorResponseType.Custom => options.Value.CustomCommandErrorResponseMapper?.Invoke(response, context.HttpContext) is { } result
                ? new HttpActionResult(result)
                : MapToPlainText(response),
            _ => MapToPlainText(response)
        };
    }

    // The results are built the way ApiControllerBase builds them, with MVC types rather than the IResult the minimal
    // API handlers use: for an [ApiController] action, the errors of a ValidationProblemDetails produced by
    // Results.ValidationProblem are dropped on the way out.
    private static IActionResult MapToValidationProblem(CommandResponse response, ExceptionContext context)
    {
        foreach (var (message, parameterName) in response.ValidationErrors)
        {
            context.ModelState.AddModelError(parameterName ?? "command", message);
        }

        // The factory is what ControllerBase.ValidationProblem() goes through as well, it applies the defaults.
        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        return new BadRequestObjectResult(factory.CreateValidationProblemDetails(context.HttpContext, context.ModelState));
    }

    private static IActionResult MapToPlainText(CommandResponse response)
    {
        return new ContentResult
        {
            Content = string.Join('\n', response.ValidationErrors.Select(x => x.Message)),
            ContentType = "text/plain",
            StatusCode = 400
        };
    }
}
