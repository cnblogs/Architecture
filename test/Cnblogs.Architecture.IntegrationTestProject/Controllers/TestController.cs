using Asp.Versioning;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Application.Commands;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using Cnblogs.Architecture.IntegrationTestProject.Orchestration;
using Cnblogs.Architecture.IntegrationTestProject.Payloads;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Cnblogs.Architecture.IntegrationTestProject.Controllers;

[ApiVersion("1")]
[Route("/api/v{version:apiVersion}/mvc")]
public class TestController(IMediator mediator) : ApiControllerBase
{
    [HttpGet("paging")]
    public Task<PagingParams?> PagingParamsAsync([FromQuery] PagingParams? pagingParams)
    {
        return Task.FromResult(pagingParams);
    }

    // limit and cursor are simple properties of the query, MVC binds them from the query string without a custom binder.
    [HttpGet("articles/by-cursor")]
    public async Task<CursorPagedList<ArticleDto>?> ListArticlesByCursorAsync([FromQuery] ListArticlesByCursorQuery<ArticleDto> query)
    {
        return await mediator.Send(query);
    }

    [HttpPut("strings/{id:int}")]
    public async Task<IActionResult> PutStringAsync(int id, [FromBody] UpdatePayload payload)
    {
        var response =
            await mediator.Send(new UpdateCommand(id, payload.NeedValidationError, payload.NeedExecutionError));
        return HandleCommandResponse(response);
    }

    [HttpGet("json/long-to-string/{id:long}")]
    public async Task<LongToStringModel?> GetLongToStringModelAsync(long id)
    {
        return await mediator.Send(new GetLongToStringQuery(id));
    }

    [HttpPost("json/long-to-string")]
    public async Task<IActionResult> CreateLongToStringModelAsync([FromBody] LongToStringModel model)
    {
        var response = await mediator.Send(new CreateLongToStringCommand(model.Id));
        return HandleCommandResponse(response);
    }

    [HttpPost("json/articles")]
    public async Task<IActionResult> CreateArticleAsync([FromBody] CreateArticlePayload payload)
    {
        var response = await mediator.Send(new CreateArticleCommand(payload.Title));
        return HandleCommandResponse(response);
    }

    [HttpPost("orchestration/strings")]
    public async Task<IActionResult> CreateStringAsync([FromBody] CreateStringProcedure procedure)
    {
        return HandleProcedureResponse(await mediator.Send(procedure));
    }

    [HttpPut("orchestration/strings/{id:int}")]
    public async Task<IActionResult> UpdateStringAsync(int id, [FromBody] UpdatePayload payload)
    {
        var response =
            await mediator.Send(new UpdateStringProcedure(id, payload.NeedValidationError, payload.NeedExecutionError));
        return HandleProcedureResponse(response);
    }

    // The query validates itself in the pipeline, an invalid id throws RequestValidationException before the handler runs.
    [HttpGet("validated-articles/{id:int}")]
    public async Task<IActionResult> GetValidatedArticleAsync(int id)
    {
        var article = await mediator.Send(new GetValidatedArticleQuery(id));
        return article is null ? NotFound() : Ok(article);
    }

    [HttpGet("orchestration/validated-articles/{id:int}")]
    public async Task<ArticleDto?> GetValidatedArticleCompositionAsync(int id)
    {
        return await mediator.Send(new GetValidatedArticleComposition(id));
    }
}
