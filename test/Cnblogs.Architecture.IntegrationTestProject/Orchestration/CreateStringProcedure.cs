using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

/// <summary>
///     Create a string through <see cref="Application.Commands.CreateCommand" />, without a view.
/// </summary>
public record CreateStringProcedure(bool NeedError, string? Data) : IProcedure;
