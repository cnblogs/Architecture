using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using MediatR;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

public class GetStringCompositionHandler(ISender sender) : ICompositionHandler<GetStringComposition, string>
{
    /// <inheritdoc />
    public async Task<string?> Handle(GetStringComposition request, CancellationToken cancellationToken)
    {
        var value = await sender.Send(
            new GetStringQuery(StringId: request.StringId, Found: request.Found),
            cancellationToken);
        return value?.ToUpperInvariant();
    }
}
