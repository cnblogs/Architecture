using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Application.Commands;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using MediatR;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

public class UpdateStringProcedureHandler(ISender sender) : IProcedureHandler<UpdateStringProcedure, string>
{
    /// <inheritdoc />
    public async Task<ProcedureResponse<string>> Handle(
        UpdateStringProcedure request,
        CancellationToken cancellationToken)
    {
        var updated = await sender.Send(
            new UpdateCommand(request.Id, request.NeedValidationError, request.NeedExecutionError),
            cancellationToken);
        if (updated.IsSuccess() == false)
        {
            return ProcedureResponse<string>.Fail(updated, nameof(UpdateCommand));
        }

        var value = await sender.Send(new GetStringQuery(StringId: request.Id), cancellationToken);
        return ProcedureResponse<string>.Success(value);
    }
}
