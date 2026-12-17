namespace Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

/// <summary>
///     Marks a component that orchestrates Commands and Queries: it sits above them and may send them. Command and
///     Query handlers never send each other, so a use case that needs several of them is an orchestration, e.g. a
///     procedure or composition in the web layer, an AI agent, or an event handler.
/// </summary>
public interface IOrchestration;
