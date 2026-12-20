using MediatR;

namespace Cnblogs.Architecture.UnitTests.Cqrs.FakeObjects;

/// <summary>
///     Serves <see cref="FakeQuery{TResponse}" /> of <see cref="string" />, for the tests that send it through a real pipeline.
/// </summary>
public class FakeStringQueryHandler : IRequestHandler<FakeQuery<string>, string>
{
    /// <inheritdoc />
    public Task<string> Handle(FakeQuery<string> request, CancellationToken cancellationToken)
    {
        return Task.FromResult("the view");
    }
}
