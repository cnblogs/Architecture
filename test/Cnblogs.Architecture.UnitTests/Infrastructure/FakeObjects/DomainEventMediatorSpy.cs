using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using MediatR;
using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;

/// <summary>
///     记录发布过的领域事件的 <see cref="IMediator" /> 替身。
/// </summary>
public sealed class DomainEventMediatorSpy
{
    /// <summary>
    ///     替身。
    /// </summary>
    public IMediator Mediator { get; } = Substitute.For<IMediator>();

    /// <summary>
    ///     已发布的领域事件。
    /// </summary>
    public List<IDomainEvent> Published { get; } = [];

    /// <summary>
    ///     最近一次发布时传给处理器的 <see cref="CancellationToken" />。
    /// </summary>
    public CancellationToken? LastToken { get; private set; }

    /// <summary>
    ///     创建替身。
    /// </summary>
    /// <param name="onPublish">发布事件时调用，用于模拟领域事件处理器。</param>
    public DomainEventMediatorSpy(Func<IDomainEvent, Task>? onPublish = null)
    {
        Mediator.Publish(Arg.Any<IDomainEvent>(), Arg.Any<CancellationToken>())
            .Returns(
                async ci =>
                {
                    LastToken = ci.Arg<CancellationToken>();
                    var domainEvent = ci.Arg<IDomainEvent>();
                    Published.Add(domainEvent);
                    if (onPublish is not null)
                    {
                        await onPublish(domainEvent);
                    }
                });
    }
}
