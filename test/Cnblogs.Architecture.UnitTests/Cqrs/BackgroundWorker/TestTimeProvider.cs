namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     A clock the tests advance by hand, so retention can be tested without waiting.
/// </summary>
public sealed class TestTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        return _utcNow;
    }

    /// <summary>
    ///     Moves the clock forward.
    /// </summary>
    /// <param name="elapsed">How much time passes.</param>
    public void Advance(TimeSpan elapsed)
    {
        _utcNow += elapsed;
    }
}
