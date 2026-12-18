using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

/// <summary>
///     List articles by cursor, the cursor is the id of the last article of the previous page.
/// </summary>
/// <param name="Limit">The maximum number of articles to return.</param>
/// <param name="Cursor">The cursor returned by the previous call.</param>
/// <typeparam name="TDto">The type of article DTO.</typeparam>
public record ListArticlesByCursorQuery<TDto>(int? Limit = null, string? Cursor = null)
    : ICursorPagedModelQuery<TDto>
    where TDto : IModel;
