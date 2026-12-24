using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Application.Errors;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Commands;

public class EnqueueBackgroundJobsCommandHandler(IBackgroundWorker backgroundWorker)
    : ICommandHandler<EnqueueBackgroundJobsCommand, BackgroundJobEnqueueResult, TestError>
{
    /// <inheritdoc />
    public async Task<CommandResponse<BackgroundJobEnqueueResult, TestError>> Handle(
        EnqueueBackgroundJobsCommand request,
        CancellationToken cancellationToken)
    {
        BackgroundJobEnqueueResult? last = null;
        for (var i = 0; i < request.Count; i++)
        {
            last = await backgroundWorker.EnqueueAsync(new RecordBackgroundJobCommand(i), request.Key, cancellationToken);
        }

        return last == null
            ? CommandResponse<BackgroundJobEnqueueResult, TestError>.Success()
            : CommandResponse<BackgroundJobEnqueueResult, TestError>.Success(last.Value);
    }
}
