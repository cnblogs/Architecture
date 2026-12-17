using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

/// <summary>
///     Read a string through <see cref="Application.Queries.GetStringQuery" /> and return it in upper case.
/// </summary>
public record GetStringComposition(int StringId, bool Found = true) : IComposition<string>;
