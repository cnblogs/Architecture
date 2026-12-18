using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Models;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

/// <summary>
///     Wrap the existing paged article query as a cursor paged list.
/// </summary>
/// <param name="Limit">The maximum number of articles to return.</param>
/// <param name="Cursor">The cursor returned by the previous call.</param>
public record ListArticlesByCursorComposition(int? Limit = null, string? Cursor = null) : ICursorPagedComposition<ArticleDto>;
