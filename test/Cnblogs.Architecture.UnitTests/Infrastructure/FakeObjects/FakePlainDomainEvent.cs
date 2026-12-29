using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;

/// <summary>
///     直接实现 <see cref="IDomainEvent" /> 而不继承 <see cref="DomainEvent" /> 的领域事件。
/// </summary>
public record FakePlainDomainEvent(int Id) : IDomainEvent;
