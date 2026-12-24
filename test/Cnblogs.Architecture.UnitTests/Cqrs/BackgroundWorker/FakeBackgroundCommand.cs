using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     A command for the background worker tests. Its handler records the execution, and fails or throws on request.
/// </summary>
public record FakeBackgroundCommand(int Id, bool Fail = false, bool Throw = false, bool ValidateOnly = false)
    : ICommand<BackgroundTestError>;
