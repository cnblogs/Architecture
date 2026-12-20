using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Models;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

/// <summary>
///     Get a single article by its numeric id, rejecting ids that can not belong to an article.
/// </summary>
/// <param name="Id">The id of the article to get, it must be greater than 0.</param>
public record GetValidatedArticleQuery(int Id) : IQuery<ArticleDto>, IValidatable
{
    /// <inheritdoc />
    public void Validate(ValidationErrors errors)
    {
        if (Id <= 0)
        {
            errors.Add(new ValidationError("Id must be greater than 0.", nameof(Id)));
        }
    }
}
