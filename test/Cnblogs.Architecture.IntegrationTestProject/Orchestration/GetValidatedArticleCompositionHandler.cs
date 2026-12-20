using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using MediatR;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

public class GetValidatedArticleCompositionHandler(ISender sender)
    : ICompositionHandler<GetValidatedArticleComposition, ArticleDto>
{
    /// <inheritdoc />
    public async Task<ArticleDto?> Handle(GetValidatedArticleComposition request, CancellationToken cancellationToken)
    {
        return await sender.Send(new GetArticleQuery(request.Id), cancellationToken);
    }
}
