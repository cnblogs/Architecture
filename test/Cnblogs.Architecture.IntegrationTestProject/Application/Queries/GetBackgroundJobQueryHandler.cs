using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

public class GetBackgroundJobQueryHandler(IBackgroundWorker backgroundWorker)
    : IQueryHandler<GetBackgroundJobQuery, BackgroundJobInfo?>
{
    /// <inheritdoc />
    public Task<BackgroundJobInfo?> Handle(GetBackgroundJobQuery request, CancellationToken cancellationToken)
    {
        return Task.FromResult(backgroundWorker.GetJob(request.DeduplicationKey));
    }
}
