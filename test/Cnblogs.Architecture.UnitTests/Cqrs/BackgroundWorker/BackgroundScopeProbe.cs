namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     A scoped service. Handlers record its id, so tests can tell whether two requests ran in the same scope.
/// </summary>
public sealed class BackgroundScopeProbe
{
    /// <summary>
    ///     Unique for each scope.
    /// </summary>
    public Guid Id { get; } = Guid.NewGuid();
}
