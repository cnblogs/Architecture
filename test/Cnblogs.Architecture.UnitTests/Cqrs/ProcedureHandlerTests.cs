using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using MediatR;
using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Cqrs;

public class ProcedureHandlerTests
{
    private class CloseError : Enumeration
    {
        public static readonly CloseError InvalidStatus = new(1, nameof(InvalidStatus));

        public CloseError(int id, string name)
            : base(id, name)
        {
        }
    }

    public record CloseCommand(long InvoiceId, bool ValidateOnly = false) : ICommand<CloseError>;

    public record CloseProcedure(long InvoiceId) : IProcedure<string>;

    public sealed class CloseProcedureHandler(ISender sender) : IProcedureHandler<CloseProcedure, string>
    {
        /// <inheritdoc />
        public async Task<ProcedureResponse<string>> Handle(CloseProcedure request, CancellationToken cancellationToken)
        {
            var closed = await sender.Send(new CloseCommand(request.InvoiceId), cancellationToken);
            return closed.IsSuccess()
                ? ProcedureResponse<string>.Success("closed")
                : ProcedureResponse<string>.Fail(closed, nameof(CloseCommand));
        }
    }

    [Fact]
    public async Task Handle_StepSucceeded_ExpectViewAsync()
    {
        // Arrange
        var sender = Substitute.For<ISender>();
        sender.Send(Arg.Any<CloseCommand>(), Arg.Any<CancellationToken>())
            .Returns(CommandResponse<CloseError>.Success());
        var handler = new CloseProcedureHandler(sender);

        // Act
        var response = await handler.Handle(new CloseProcedure(1), CancellationToken.None);

        // Assert
        Assert.True(response.IsSuccess());
        Assert.Equal("closed", response.Response);
    }

    [Fact]
    public async Task Handle_StepFailed_ExpectStepResponseInFailureAsync()
    {
        // Arrange
        var sender = Substitute.For<ISender>();
        sender.Send(Arg.Any<CloseCommand>(), Arg.Any<CancellationToken>())
            .Returns(CommandResponse<CloseError>.Fail(CloseError.InvalidStatus));
        var handler = new CloseProcedureHandler(sender);

        // Act
        var response = await handler.Handle(new CloseProcedure(1), CancellationToken.None);

        // Assert
        Assert.False(response.IsSuccess());
        Assert.Equal(nameof(CloseCommand), response.FailedStep);
        var failedStep = Assert.IsType<CommandResponse<CloseError>>(response.Failure);
        Assert.Equal(CloseError.InvalidStatus, failedStep.ErrorCode);
    }
}
