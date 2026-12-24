using System.Collections.Concurrent;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     Records what the background worker test handlers did. While <see cref="Blocker" /> is set, handlers do not
///     return until it releases them, so a test can keep the worker busy on one request.
/// </summary>
public sealed class BackgroundExecutionLog
{
    private readonly ConcurrentQueue<(int Id, Guid ScopeId)> _executed = new();

    /// <summary>
    ///     The requests that started executing, in the order they started, each with the scope it ran in.
    /// </summary>
    public (int Id, Guid ScopeId)[] Executed => _executed.ToArray();

    /// <summary>
    ///     When set, handlers wait for its task before returning.
    /// </summary>
    public TaskCompletionSource? Blocker { get; set; }

    /// <summary>
    ///     Called by a handler when a request starts executing.
    /// </summary>
    /// <param name="id">The id of the request.</param>
    /// <param name="scopeId">The scope the handler was resolved from.</param>
    public void Record(int id, Guid scopeId)
    {
        _executed.Enqueue((id, scopeId));
    }

    /// <summary>
    ///     Keeps the handler in the request until <see cref="Blocker" /> releases it.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token of the request.</param>
    public async Task WaitUntilReleasedAsync(CancellationToken cancellationToken)
    {
        if (Blocker is { } blocker)
        {
            await blocker.Task.WaitAsync(cancellationToken);
        }
    }
}
