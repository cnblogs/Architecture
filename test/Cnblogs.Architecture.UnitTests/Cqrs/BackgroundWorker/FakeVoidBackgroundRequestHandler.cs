using MediatR;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     Serves <see cref="FakeVoidBackgroundRequest" /> the same way <see cref="FakeBackgroundCommandHandler" /> serves
///     its command.
/// </summary>
public class FakeVoidBackgroundRequestHandler(BackgroundExecutionLog log, BackgroundScopeProbe probe)
    : IRequestHandler<FakeVoidBackgroundRequest>
{
    /// <inheritdoc />
    public async Task Handle(FakeVoidBackgroundRequest request, CancellationToken cancellationToken)
    {
        log.Record(request.Id, probe.Id);
        await log.WaitUntilReleasedAsync(cancellationToken);
    }
}
