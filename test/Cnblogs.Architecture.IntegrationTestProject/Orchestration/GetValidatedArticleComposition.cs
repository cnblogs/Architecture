using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.IntegrationTestProject.Models;

namespace Cnblogs.Architecture.IntegrationTestProject.Orchestration;

/// <summary>
///     Read an article through <see cref="Application.Queries.GetArticleQuery" />, rejecting ids that can not belong
///     to an article.
/// </summary>
/// <param name="Id">The id of the article to get, it must be greater than 0.</param>
public record GetValidatedArticleComposition(int Id) : IComposition<ArticleDto>, IValidatable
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
