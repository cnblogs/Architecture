using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Application.Errors;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Commands;

/// <summary>
///     A request that runs in the background and records its id.
/// </summary>
public record RecordBackgroundJobCommand(int Id, bool ValidateOnly = false) : ICommand<TestError>;
