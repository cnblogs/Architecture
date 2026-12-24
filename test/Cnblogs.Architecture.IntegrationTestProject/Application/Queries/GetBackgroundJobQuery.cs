using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

/// <summary>
///     The background job enqueued with a deduplication key, by <see cref="IBackgroundWorker.GetJob" />.
/// </summary>
public record GetBackgroundJobQuery(string DeduplicationKey) : IQuery<BackgroundJobInfo?>;
