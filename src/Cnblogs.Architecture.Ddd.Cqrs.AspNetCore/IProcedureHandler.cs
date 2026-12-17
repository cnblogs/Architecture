using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     Handler for <see cref="IProcedure" />, it may inject <c>ISender</c> to send Commands and Queries.
/// </summary>
/// <typeparam name="TProcedure">The type of procedure to handle.</typeparam>
public interface IProcedureHandler<TProcedure> : IRequestHandler<TProcedure, ProcedureResponse>
    where TProcedure : IProcedure;
