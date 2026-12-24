using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Application.Errors;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Commands;

/// <summary>
///     Enqueues <see cref="RecordBackgroundJobCommand" /> requests to the background worker, optionally sharing a
///     deduplication key. Returns the result of the last enqueue, so the caller gets the key back.
/// </summary>
public record EnqueueBackgroundJobsCommand(int Count, string? Key = null, bool ValidateOnly = false)
    : ICommand<BackgroundJobEnqueueResult, TestError>;
