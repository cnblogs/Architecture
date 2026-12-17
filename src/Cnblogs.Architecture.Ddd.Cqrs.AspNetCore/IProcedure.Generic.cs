using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     A <see cref="IProcedure" /> that returns a view when all steps succeeded.
/// </summary>
/// <typeparam name="TView">The type of the view to return.</typeparam>
/// <remarks>
///     Like <see cref="IProcedure" />, it is not a transaction and the response of the failed step is reported to
///     the caller. See <see cref="IProcedure" /> for details.
/// </remarks>
public interface IProcedure<TView> : IOrchestration, IRequest<ProcedureResponse<TView>>, IEnrichableRequest;
