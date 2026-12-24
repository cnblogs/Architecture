using System.Reflection;
using System.Security.Claims;
using Cnblogs.Architecture.Ddd.Cqrs.AgentFramework;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;
using Cnblogs.Architecture.Ddd.Cqrs.Mcp;
using Cnblogs.Architecture.Ddd.EventBus.Abstractions;
using Cnblogs.Architecture.Ddd.EventBus.Dapr;
using Cnblogs.Architecture.IntegrationTestProject;
using Cnblogs.Architecture.IntegrationTestProject.Application.Commands;
using Cnblogs.Architecture.IntegrationTestProject.Application.Queries;
using Cnblogs.Architecture.IntegrationTestProject.Infrastructure;
using Cnblogs.Architecture.IntegrationTestProject.Models;
using Cnblogs.Architecture.IntegrationTestProject.Orchestration;
using Cnblogs.Architecture.IntegrationTestProject.Payloads;
using Cnblogs.Architecture.TestIntegrationEvents;
using Microsoft.AspNetCore.Mvc;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCqrs(Assembly.GetExecutingAssembly(), typeof(TestIntegrationEvent).Assembly)
    .AddLongToStringJsonConverter()
    .AddDefaultIdProvider(0)
    .AddEventBus(o => o.UseDapr(Constants.AppName))
    .AddEnrichers()
    .AddBackgroundWorker()
    .AddAgentFramework()
    .AddMcp()
    .AddDefaultDateTimeAndRandomProvider();

builder.Services.AddControllers().AddCqrsModelBinderProvider().AddLongToStringJsonConverter();

// Injected into the MCP tool factory below, like an application service would be.
builder.Services.AddScoped<ITenantProvider, RequestTenantProvider>();

// Filled by the background jobs below, read by the executions query.
builder.Services.AddSingleton<BackgroundJobExecutionStore>();

builder.Services.AddCnblogsApiVersioning();

var app = builder.Build();

app.UseAuthorization();

app.MapControllers();

var apis = app.NewVersionedApi();
var v1 = apis.MapGroup("/api/v{version:apiVersion}").HasApiVersion(1);
v1.MapQuery<GetStringQuery>(
    "apps/{appId}/strings/{stringId:int}/value",
    MapNullableRouteParameter.Enable,
    enableHead: true);
v1.MapQuery(
    "strings/{stringId:int}",
    async (int stringId, [FromQuery] bool found = true)
        => await Task.FromResult(new GetStringQuery(StringId: stringId, Found: found)));
v1.MapQuery<ListStringsQuery>("strings");
v1.MapQuery<GetArticleQuery>("articles/{id:int}");
v1.MapQuery<ListArticlesQuery<ArticleDto>>("articles");
v1.MapQuery<ListArticlesQuery<ArticleDto>>("articles/page:{pageIndex}-{pageSize}");
v1.MapQuery<ListArticlesByCursorQuery<ArticleDto>>("articles/by-cursor");
v1.MapQuery<GetLongToStringQuery>("long-to-string/{id:long}");
v1.MapQuery<GetValidatedArticleQuery>("validated-articles/{id:int}");
v1.MapCommand<CreateLongToStringCommand>("long-to-string");
v1.MapCommand("articles", ([FromBody] CreateArticlePayload payload) => new CreateArticleCommand(payload.Title));
v1.MapCommand(
    "strings",
    (CreatePayload payload) => Task.FromResult(new CreateCommand(payload.NeedError, payload.Data)));
v1.MapCommand(
    "strings/{id:int}",
    (int id, UpdatePayload payload) => new UpdateCommand(id, payload.NeedValidationError, payload.NeedExecutionError));
v1.MapCommand<DeleteCommand>("strings/{id:int}");

// background worker: the enqueue command queues requests and returns the deduplication key, the queries report
// the status of one job and which jobs executed
v1.MapPostCommand(
    "background-jobs:enqueue",
    (EnqueueBackgroundJobsPayload payload) => new EnqueueBackgroundJobsCommand(payload.Count, payload.Key));
v1.MapQuery<GetBackgroundJobQuery>("background-jobs/{deduplicationKey}");
v1.MapQuery<GetBackgroundJobExecutionsQuery>("background-jobs/executions");

// v2 mirrors part of the v1 surface, so generated agents exercise the multi-version split path.
var v2 = apis.MapGroup("/api/v{version:apiVersion}").HasApiVersion(2);
v2.MapQuery<ListStringsQuery>("strings");
v2.MapQuery<GetArticleQuery>("articles/{id:int}");

// generic command map
v1.MapPostCommand<CreateCommand>("generic-map/strings");
v1.MapPutCommand<UpdateCommand>("generic-map/strings");
v1.MapDeleteCommand<DeleteCommand>("generic-map/strings/{id:int}");

// procedures and compositions: web layer orchestrations over the commands and queries above
v1.MapPostProcedure<CreateStringProcedure>("orchestration/strings");
v1.MapPostProcedure(
    "orchestration/strings/{id:int}:update",
    (int id, [FromBody] UpdatePayload payload)
        => new UpdateStringProcedure(id, payload.NeedValidationError, payload.NeedExecutionError));
v1.MapProcedure(
    "orchestration/strings/{id:int}:updateWithoutBody",
    ([AsParameters] UpdateStringProcedure procedure) => procedure,
    HttpMethod.Put);
v1.MapComposition<GetStringComposition>("orchestration/strings/{stringId:int}", enableHead: true);
v1.MapComposition<ListArticlesByCursorComposition>("articles/wrapped-by-cursor");
v1.MapComposition<GetValidatedArticleComposition>("orchestration/articles/{id:int}");

app.Subscribe<TestIntegrationEvent>();

// AI agent entry point: coexists with the MapCommand/MapQuery HTTP endpoints above.
// POST { "prompt": "..." } to /agents/articles and the typed ArticlesAgent orchestrates its allowed [AgentTool]-tagged Commands/Queries.
// TODO: register an IChatClient (default or keyed) for the endpoint to resolve and actually run the agent.
app.MapAgent<ArticlesAgent>("/agents/articles");

// MCP tools: delegate-first, the same style as MapCommand/MapQuery above. The ClaimsPrincipal parameter is
// injected by the framework (hidden from the tool schema), so the model cannot forge it; the record-bound
// overload flattens the query's constructor parameters into the schema automatically.
var articles = app.MapMcpToolGroup("articles");
articles.MapMcpTool("get", (int id) => new GetArticleQuery(id), "Get an article by id.");
articles.MapMcpTool<GetArticleQuery>("get_by_record"); // description/param docs come from the record's XML doc
articles.MapMcpTool<ListArticlesByCursorComposition>("list_by_cursor", "List articles page by cursor.");
articles.MapMcpTool<ListArticlesByCursorQuery<ArticleDto>>("list_by_keyset_cursor", "List articles page by keyset cursor.");
articles.MapMcpTool(
    "create",
    (ClaimsPrincipal _, string title) => new CreateArticleCommand(title),
    "Create an article.");
// Failures are reported with isError: true, the validation errors of a Query or Composition included.
articles.MapMcpTool(
    "update",
    (int id, bool needValidationError = false, bool needExecutionError = false)
        => new UpdateCommand(id, needValidationError, needExecutionError),
    "Update a string.");
articles.MapMcpTool<GetValidatedArticleQuery>("get_validated");
articles.MapMcpTool<GetValidatedArticleComposition>("get_validated_composition");
// ClaimsPrincipal and DI-registered services are resolved by the framework and hidden from the tool schema, so the model
// can neither see nor forge them.
articles.MapMcpTool(
    "whoami",
    (ClaimsPrincipal user, ITenantProvider tenant) => new GetCallerQuery(user.Identity?.Name ?? "anonymous", tenant.Tenant),
    "Get the calling user and tenant.");
// MCP context types are provided by the MCP SDK for each request and hidden from the schema the same way.
articles.MapMcpTool(
    "progress",
    (IProgress<ProgressNotificationValue> progress, RequestContext<CallToolRequestParams> request, McpServer server)
        => new GetCallerQuery(Describe(progress), $"request:{request.Params.Name}|{Describe(server)}"),
    "Report the MCP request context.");

// MCP entry point: serves the tools above over Streamable HTTP, coexisting with the MapCommand/MapQuery
// endpoints and the agent endpoint. Tool calls dispatch in-process via IMediator, with the request-scoped
// services of each MCP request.
app.MapMcp("/mcp");

app.Run();

// Reports whether an injected parameter actually arrived, for the MCP tool above and the tests calling it.
static string Describe<T>(T? value)
    where T : class
    => value is null ? "null" : "provided";

namespace Cnblogs.Architecture.IntegrationTestProject
{
    // ReSharper disable once PartialTypeWithSinglePart
    public partial class Program;
}
