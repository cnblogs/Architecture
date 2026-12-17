using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Application.Commands;
using MediatR;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

public class CreateStringProcedureHandler(ISender sender) : IProcedureHandler<CreateStringProcedure>
{
    /// <inheritdoc />
    public async Task<ProcedureResponse> Handle(CreateStringProcedure request, CancellationToken cancellationToken)
    {
        var created = await sender.Send(new CreateCommand(request.NeedError, request.Data), cancellationToken);
        if (created.IsSuccess() == false)
        {
            return ProcedureResponse.Fail(created, nameof(CreateCommand));
        }

        return ProcedureResponse.Success();
    }
}
