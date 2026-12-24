using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     Serves <see cref="FakeBackgroundCommand" />: records the execution, then fails or throws as the command asks.
/// </summary>
public class FakeBackgroundCommandHandler(BackgroundExecutionLog log, BackgroundScopeProbe probe)
    : ICommandHandler<FakeBackgroundCommand, BackgroundTestError>
{
    /// <inheritdoc />
    public async Task<CommandResponse<BackgroundTestError>> Handle(
        FakeBackgroundCommand request,
        CancellationToken cancellationToken)
    {
        log.Record(request.Id, probe.Id);
        if (request.Throw)
        {
            throw new InvalidOperationException("The request failed.");
        }

        await log.WaitUntilReleasedAsync(cancellationToken);
        return request.Fail
            ? CommandResponse<BackgroundTestError>.Fail(BackgroundTestError.Default)
            : CommandResponse<BackgroundTestError>.Success();
    }
}
