using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     Handler for <see cref="IProcedure{TView}" />, it may inject <c>ISender</c> to send Commands and Queries.
/// </summary>
/// <typeparam name="TProcedure">The type of procedure to handle.</typeparam>
/// <typeparam name="TView">The type of the view to return.</typeparam>
public interface IProcedureHandler<TProcedure, TView> : IRequestHandler<TProcedure, ProcedureResponse<TView>>
    where TProcedure : IProcedure<TView>;
