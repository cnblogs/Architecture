using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     A web layer request that consists of multiple Commands and/or Queries, sent in sequence by its handler.
///     Handlers may inject <c>ISender</c>; Command and Query handlers must not.
/// </summary>
/// <remarks>
///     A procedure is not a transaction, every Command it sends commits on its own. When a step fails, return the
///     step's response with <see cref="ProcedureResponse.Fail(CommandResponse, string?)" />, it is then reported to
///     the caller as if the step was executed directly.
/// </remarks>
public interface IProcedure : IOrchestration, IRequest<ProcedureResponse>, IEnrichableRequest;
