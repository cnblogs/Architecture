using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     A read-only orchestration in the web layer. It combines multiple Queries (or other data sources) into one
///     view, and returns the view directly.
/// </summary>
/// <typeparam name="TView">The type of the view to return.</typeparam>
/// <remarks>
///     Like <see cref="IQuery{TView}" />, a <c>null</c> view is mapped to 404. Handlers may inject <c>ISender</c>
///     to send Queries.
/// </remarks>
public interface IComposition<TView> : IOrchestration, IRequest<TView?>, IEnrichableRequest;
