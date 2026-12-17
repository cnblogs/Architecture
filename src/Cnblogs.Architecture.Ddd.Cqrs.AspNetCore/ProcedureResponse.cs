using System.Text.Json.Serialization;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     Response returned by <see cref="IProcedure" />.
/// </summary>
/// <remarks>
///     When one of the steps failed, <see cref="Failure" /> holds the response of that step and the HTTP response
///     is mapped with it instead of this instance. The caller then gets exactly what it would get if the failed
///     step was called directly.
/// </remarks>
public record ProcedureResponse : CommandResponse
{
    /// <summary>
    ///     The response of the first failed step. It is <c>null</c> when all steps succeeded, or when the procedure
    ///     itself did not pass validation.
    /// </summary>
    [JsonIgnore]
    public CommandResponse? Failure { get; init; }

    /// <summary>
    ///     The name of the failed step, used for logging. <c>null</c> if not provided.
    /// </summary>
    [JsonIgnore]
    public string? FailedStep { get; init; }

    /// <inheritdoc />
    public override bool IsSuccess()
    {
        return Failure is null && base.IsSuccess();
    }

    /// <inheritdoc />
    public override string GetErrorMessage()
    {
        return Failure?.GetErrorMessage() ?? base.GetErrorMessage();
    }

    /// <summary>
    ///     Create a successful <see cref="ProcedureResponse" />, for procedures that have no view to return.
    /// </summary>
    /// <returns>A successful <see cref="ProcedureResponse" />.</returns>
    public static ProcedureResponse Success()
    {
        return new ProcedureResponse();
    }

    /// <summary>
    ///     Create a <see cref="ProcedureResponse" /> for a failed step.
    /// </summary>
    /// <param name="failure">The response of the failed step.</param>
    /// <param name="step">The name of the failed step, used for logging.</param>
    /// <returns>A failed <see cref="ProcedureResponse" /> that reports the given step.</returns>
    public static ProcedureResponse Fail(CommandResponse failure, string? step = null)
    {
        return new ProcedureResponse { Failure = failure, FailedStep = step };
    }
}
