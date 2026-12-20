using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Infrastructure;
using Cnblogs.Architecture.IntegrationTestProject.Models;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

public class GetValidatedArticleQueryHandler : IQueryHandler<GetValidatedArticleQuery, ArticleDto>
{
    /// <inheritdoc />
    public Task<ArticleDto?> Handle(GetValidatedArticleQuery request, CancellationToken cancellationToken)
    {
        return Task.FromResult(TestData.Articles.FirstOrDefault(x => x.Id == request.Id));
    }
}
