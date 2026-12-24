using MediatR;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     A request without a response, to cover the requests that are not commands.
/// </summary>
public record FakeVoidBackgroundRequest(int Id) : IRequest;
