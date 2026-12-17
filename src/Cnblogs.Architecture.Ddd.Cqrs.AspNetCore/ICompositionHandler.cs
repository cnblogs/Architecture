using MediatR;

namespace Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

/// <summary>
///     Handler for <see cref="IComposition{TView}" />, it may inject <c>ISender</c> to send Queries.
/// </summary>
/// <typeparam name="TComposition">The type of composition to handle.</typeparam>
/// <typeparam name="TView">The type of the view to return.</typeparam>
public interface ICompositionHandler<TComposition, TView> : IRequestHandler<TComposition, TView?>
    where TComposition : IComposition<TView>;
