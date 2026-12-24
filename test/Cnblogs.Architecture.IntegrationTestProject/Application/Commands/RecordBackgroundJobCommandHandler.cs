using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Application.Errors;
using Cnblogs.Architecture.IntegrationTestProject.Infrastructure;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Commands;

public class RecordBackgroundJobCommandHandler(BackgroundJobExecutionStore store)
    : ICommandHandler<RecordBackgroundJobCommand, TestError>
{
    /// <inheritdoc />
    public Task<CommandResponse<TestError>> Handle(
        RecordBackgroundJobCommand request,
        CancellationToken cancellationToken)
    {
        store.Record(request.Id);
        return Task.FromResult(CommandResponse<TestError>.Success());
    }
}
