using System.Collections.Concurrent;

namespace Cnblogs.Architecture.IntegrationTestProject.Infrastructure;

/// <summary>
///     Records the background jobs that executed, for the tests to poll.
/// </summary>
public sealed class BackgroundJobExecutionStore
{
    private readonly ConcurrentQueue<int> _executed = new();

    /// <summary>
    ///     The ids of the executed jobs, in the order they executed.
    /// </summary>
    public int[] Executed => _executed.ToArray();

    /// <summary>
    ///     Records an executed job.
    /// </summary>
    /// <param name="id">The id of the job.</param>
    public void Record(int id)
    {
        _executed.Enqueue(id);
    }
}
