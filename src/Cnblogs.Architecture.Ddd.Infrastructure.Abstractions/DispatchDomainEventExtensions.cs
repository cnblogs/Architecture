using Cnblogs.Architecture.Ddd.Domain.Abstractions;

// ReSharper disable once CheckNamespace
namespace MediatR;

/// <summary>
///     发布领域事件的拓展方法。
/// </summary>
public static class DispatchDomainEventExtensions
{
    /// <summary>
    ///     发布领域事件。所有事件都会尝试发布，处理器抛出的异常在全部发布完成后以 <see cref="AggregateException" /> 抛出，
    ///     处理器因 <paramref name="cancellationToken" /> 取消而抛出的异常会直接向上传递。
    /// </summary>
    /// <param name="mediator"><see cref="IMediator" />。</param>
    /// <param name="events">要发布的领域事件。</param>
    /// <param name="cancellationToken">传递给事件处理器的 <see cref="CancellationToken" />。</param>
    /// <exception cref="AggregateException">一个或多个事件处理器抛出了异常。</exception>
    public static async Task DispatchDomainEventsAsync(
        this IMediator mediator,
        IEnumerable<IDomainEvent> events,
        CancellationToken cancellationToken = default)
    {
        List<Exception>? exceptions = null;
        foreach (var domainEvent in events)
        {
            try
            {
                await mediator.Publish(domainEvent, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                exceptions ??= [];
                exceptions.Add(exception);
            }
        }

        if (exceptions?.Count > 0)
        {
            throw new AggregateException(exceptions);
        }
    }
}
