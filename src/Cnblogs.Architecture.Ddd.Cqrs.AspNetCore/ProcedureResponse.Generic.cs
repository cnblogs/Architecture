using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     Response returned by <see cref="IProcedure{TView}" />.
/// </summary>
/// <typeparam name="TView">The type of the view to return when all steps succeeded.</typeparam>
/// <remarks>
///     Like <see cref="ProcedureResponse" />, the response of the failed step is reported to the caller. See
///     <see cref="ProcedureResponse" /> for details.
/// </remarks>
public record ProcedureResponse<TView> : ProcedureResponse, IObjectResponse
{
    /// <summary>
    ///     The view to return. It is <c>null</c> when a step failed, or when the procedure succeeded without a view.
    /// </summary>
    public TView? Response { get; init; }

    /// <inheritdoc />
    public object? GetResult()
    {
        return Response;
    }

    /// <summary>
    ///     Create a successful <see cref="ProcedureResponse{TView}" /> without a view.
    /// </summary>
    /// <returns>A successful <see cref="ProcedureResponse{TView}" />.</returns>
    public static new ProcedureResponse<TView> Success()
    {
        return new ProcedureResponse<TView>();
    }

    /// <summary>
    ///     Create a successful <see cref="ProcedureResponse{TView}" /> with the given view.
    /// </summary>
    /// <param name="view">The view to return.</param>
    /// <returns>A successful <see cref="ProcedureResponse{TView}" />.</returns>
    public static ProcedureResponse<TView> Success(TView? view)
    {
        return new ProcedureResponse<TView> { Response = view };
    }

    /// <summary>
    ///     Create a <see cref="ProcedureResponse{TView}" /> for a failed step.
    /// </summary>
    /// <param name="failure">The response of the failed step.</param>
    /// <param name="step">The name of the failed step, used for logging.</param>
    /// <returns>A failed <see cref="ProcedureResponse{TView}" /> that reports the given step.</returns>
    public static new ProcedureResponse<TView> Fail(CommandResponse failure, string? step = null)
    {
        return new ProcedureResponse<TView> { Failure = failure, FailedStep = step };
    }
}
