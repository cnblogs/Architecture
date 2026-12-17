using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

public class GetCallerQueryHandler : IQueryHandler<GetCallerQuery, string>
{
    /// <inheritdoc />
    public async Task<string?> Handle(GetCallerQuery request, CancellationToken cancellationToken)
    {
        return await Task.FromResult($"{request.UserId}|{request.Tenant}");
    }
}
