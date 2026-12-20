using MediatR;

using Microsoft.Extensions.Logging;

namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     Validate requests that implements <see cref="IValidatable" />. When validation fails, the errors are returned in
///     the response when it is an <see cref="IValidationResponse" /> (e.g. a Command), otherwise a
///     <see cref="RequestValidationException" /> is thrown (e.g. for a Query or a Composition). The handler is not
///     called in either case.
/// </summary>
/// <typeparam name="TRequest">The type of request.</typeparam>
/// <typeparam name="TResponse">The type of response.</typeparam>
public partial class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IValidatable, IRequest<TResponse>
{
    // How a failed validation is reported for this response type, decided once per closed generic type.
    private static readonly Func<ValidationErrors, TResponse>? CreateFailedResponse = CreateFailedResponseFactory();

    private readonly ILogger<ValidationBehavior<TRequest, TResponse>> _logger;

    /// <summary>
    ///     Create a new <see cref="ValidationBehavior{TRequest,TResponse}" />.
    /// </summary>
    /// <param name="logger">The log provider.</param>
    public ValidationBehavior(ILogger<ValidationBehavior<TRequest, TResponse>> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        LogValidating(request.GetType().Name);
        var errors = new ValidationErrors();
        request.Validate(errors);
        if (errors.Count == 0)
        {
            return await next(cancellationToken);
        }

        LogValidationFailedWithError(request.GetType().Name, request, errors.First().Message);
        if (CreateFailedResponse is { } createFailedResponse)
        {
            return createFailedResponse(errors);
        }

        throw new RequestValidationException(errors);
    }

    private static Func<ValidationErrors, TResponse>? CreateFailedResponseFactory()
    {
        // Only a response that is an IValidationResponse can carry the errors back, e.g. the response of a Command.
        if (typeof(IValidationResponse).IsAssignableFrom(typeof(TResponse)) == false
            || typeof(TResponse).GetConstructor(Type.EmptyTypes) == null)
        {
            return null;
        }

        // The constraints of FailedResponseFactory<T> can not be expressed on this class, so the factory is closed by
        // reflection once per response type. Creating a failed response stays compile time checked that way. Being
        // nested, its type arguments are the ones of this class followed by its own.
        return typeof(FailedResponseFactory<>)
            .MakeGenericType(typeof(TRequest), typeof(TResponse), typeof(TResponse))
            .GetMethod("Create")!
            .CreateDelegate<Func<ValidationErrors, TResponse>>();
    }

    private static class FailedResponseFactory<T>
        where T : IValidationResponse, new()
    {
        public static T Create(ValidationErrors errors)
        {
            return new T
            {
                IsValidationError = true,
                ErrorMessage = errors.First().Message,
                ValidationErrors = errors
            };
        }
    }

    [LoggerMessage(LogLevel.Information, "----- Validating request {RequestType}")]
    partial void LogValidating(string requestType);

    [LoggerMessage(LogLevel.Warning, "----- Validation failed with error, type: {RequestType}, Request: {Request}, Message: {Message}")]
    partial void LogValidationFailedWithError(string requestType, TRequest request, string message);
}
