using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Infrastructure;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

public class GetBackgroundJobExecutionsQueryHandler(BackgroundJobExecutionStore store)
    : IListQueryHandler<GetBackgroundJobExecutionsQuery, List<int>>
{
    /// <inheritdoc />
    public Task<List<int>> Handle(GetBackgroundJobExecutionsQuery request, CancellationToken cancellationToken)
    {
        return Task.FromResult(store.Executed.ToList());
    }
}
