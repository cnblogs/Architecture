namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     Thrown by <see cref="ValidationBehavior{TRequest, TResponse}" /> when an <see cref="IValidatable" /> request fails
///     validation and its response can not carry the validation errors, e.g. a Query or a Composition. Requests whose
///     response is an <see cref="IValidationResponse" /> get the errors in their response instead.
/// </summary>
/// <remarks>
///     <see cref="Response" /> describes the errors the way a failed Command does, so an entry point maps them like any
///     other validation error: HTTP 400, or <c>isError: true</c> for an MCP tool.
/// </remarks>
public sealed class RequestValidationException : Exception
{
    /// <summary>
    ///     Create a <see cref="RequestValidationException" /> carrying the given validation errors.
    /// </summary>
    /// <param name="errors">The validation errors, it must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="errors" /> is empty.</exception>
    public RequestValidationException(ValidationErrors errors)
        : base(GetFirstMessage(errors))
    {
        Response = new CommandResponse
        {
            IsValidationError = true,
            ErrorMessage = Message,
            ValidationErrors = errors
        };
    }

    /// <summary>
    ///     The failed response, it carries the validation errors the way a failed Command does.
    /// </summary>
    public CommandResponse Response { get; }

    private static string GetFirstMessage(ValidationErrors errors)
    {
        if (errors.Count == 0)
        {
            throw new ArgumentException("Validation errors must not be empty.", nameof(errors));
        }

        return errors.First().Message;
    }
}
