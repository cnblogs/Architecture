using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

/// <summary>
///     Update a string through <see cref="Application.Commands.UpdateCommand" />, then return its value.
/// </summary>
public record UpdateStringProcedure(int Id, bool NeedValidationError, bool NeedExecutionError) : IProcedure<string>;
