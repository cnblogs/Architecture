using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using MediatR;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

public sealed class ListArticlesByCursorCompositionHandler(ISender sender)
    : CursorPagedCompositionHandlerBase<ListArticlesByCursorComposition, ListArticlesQuery<ArticleDto>, ArticleDto>(sender)
{
    /// <inheritdoc />
    protected override ListArticlesQuery<ArticleDto> CreatePageQuery(
        ListArticlesByCursorComposition request,
        PagingParams? pagingParams)
    {
        return new ListArticlesQuery<ArticleDto>(pagingParams, null);
    }
}
