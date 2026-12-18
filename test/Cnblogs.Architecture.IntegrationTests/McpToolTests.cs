using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.IntegrationTests;

public class McpToolTests
{
    private const string TestScheme = "test";
    private const string TestUserHeader = "X-Test-User";

    [Theory]
    [InlineData(null, "anonymous")]
    [InlineData("alice", "alice")]
    public async Task CallTool_AuthenticatedUserAndDiService_AreResolvedFromTheRequestAsync(string? user, string expectedUser)
    {
        // Arrange — a test scheme signs the user in from a header, the way AddAuthentication() does it in an application.
        var builder = new WebApplicationFactory<Program>().WithWebHostBuilder(
            webHost => webHost.ConfigureTestServices(
                services =>
                {
                    services.AddAuthentication(TestScheme)
                        .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(TestScheme, _ => { });
                    services.AddSingleton<IStartupFilter, UseAuthenticationStartupFilter>();
                }));
        var client = builder.CreateClient();
        if (user is not null)
        {
            client.DefaultRequestHeaders.Add(TestUserHeader, user);
        }

        // Act
        var result = await PostMcpAsync(client, "tools/call", """{"name":"articles_whoami","arguments":{}}""");

        // Assert — the user is the one the authentication middleware signed in, the tenant comes from the scoped DI service.
        Assert.Equal($"{expectedUser}|tenant-from-di", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task CallTool_McpContextParameters_AreProvidedForEachRequestAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var result = await PostMcpAsync(client, "tools/call", """{"name":"articles_progress","arguments":{}}""");

        // Assert — the request context is the one of this call, progress reporting and the server are provided as well.
        Assert.Equal("provided|request:articles_progress|provided", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task ListTools_InjectedParameters_AreNotExposedToTheModelAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var tools = await PostMcpAsync(client, "tools/list", "{}");

        // Assert
        var properties = tools.GetProperty("tools").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("inputSchema").GetProperty("properties"));
        Assert.Empty(properties["articles_whoami"].EnumerateObject());
        Assert.Empty(properties["articles_progress"].EnumerateObject());
        Assert.Equal(["title"], properties["articles_create"].EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id"], properties["articles_get"].EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task CallTool_CursorPagedComposition_ExposesOptionalCursorAndLimitAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var tools = await PostMcpAsync(client, "tools/list", "{}");
        var properties = tools.GetProperty("tools").EnumerateArray()
            .First(t => t.GetProperty("name").GetString() == "articles_list_by_cursor")
            .GetProperty("inputSchema").GetProperty("properties");
        var result = await PostMcpAsync(client, "tools/call", """{"name":"articles_list_by_cursor","arguments":{"limit":1}}""");

        // Assert — the model sees cursor and limit instead of pagingParams, limit is optional, and nextCursor is returned to continue.
        Assert.Equal(
            ["cursor", "limit"],
            properties.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(
            "The cursor returned as nextCursor or prevCursor by a previous call, omit it to start from the first page.",
            properties.GetProperty("cursor").GetProperty("description").GetString());
        Assert.True(properties.GetProperty("limit").TryGetProperty("default", out _));
        var text = result.GetProperty("content")[0].GetProperty("text").GetString();
        var list = JsonDocument.Parse(text!).RootElement;
        Assert.Equal(1, list.GetProperty("items")[0].GetProperty("id").GetInt32());
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
        // MCP serialization omits null properties, so hasNext/hasPrev are the explicit signals that nothing follows.
        Assert.False(list.TryGetProperty("nextCursor", out _));
        Assert.False(list.GetProperty("hasNext").GetBoolean());
        Assert.False(list.GetProperty("hasPrev").GetBoolean());
    }

    [Fact]
    public async Task CallTool_CursorPagedQuery_HasNextTellsWhetherToContinueAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var firstPage = await CallToolAsync(client, "articles_list_by_keyset_cursor", """{"limit":2}""");
        var cursor = firstPage.GetProperty("nextCursor").GetString();
        var secondPage = await CallToolAsync(
            client,
            "articles_list_by_keyset_cursor",
            $$"""{"limit":2,"cursor":{{JsonSerializer.Serialize(cursor)}}}""");

        // Assert — the model continues while hasNext is true and passes nextCursor back unchanged.
        Assert.Equal([1, 2], firstPage.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()));
        Assert.Equal("2", cursor);
        Assert.True(firstPage.GetProperty("hasNext").GetBoolean());
        Assert.False(firstPage.GetProperty("hasPrev").GetBoolean());
        Assert.False(firstPage.TryGetProperty("prevCursor", out _));
        Assert.Equal([3, 4], secondPage.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()));
        Assert.Equal("4", secondPage.GetProperty("nextCursor").GetString());
        Assert.True(secondPage.GetProperty("hasNext").GetBoolean());
        Assert.Equal("-3", secondPage.GetProperty("prevCursor").GetString());
        Assert.True(secondPage.GetProperty("hasPrev").GetBoolean());
    }

    [Fact]
    public async Task CallTool_CursorPagedQuery_PrevCursorTellsWhetherToGoBackAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act — prevCursor is passed back as cursor, the same single parameter, to go backwards.
        var secondPage = await CallToolAsync(client, "articles_list_by_keyset_cursor", """{"limit":2,"cursor":"2"}""");
        var firstPage = await CallToolAsync(
            client,
            "articles_list_by_keyset_cursor",
            $$"""{"limit":2,"cursor":{{JsonSerializer.Serialize(secondPage.GetProperty("prevCursor").GetString())}}}""");

        // Assert
        Assert.Equal("-3", secondPage.GetProperty("prevCursor").GetString());
        Assert.Equal([1, 2], firstPage.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()));
        Assert.False(firstPage.GetProperty("hasPrev").GetBoolean());
        Assert.False(firstPage.TryGetProperty("prevCursor", out _));
        Assert.Equal("2", firstPage.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task CallTool_CursorPagedQuery_NoLimit_PageSizeIsDecidedByServerAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act — MCP does not require a page size, the server picks one when the model omits limit.
        var result = await CallToolAsync(client, "articles_list_by_keyset_cursor", "{}");

        // Assert
        Assert.Equal(5, result.GetProperty("items").GetArrayLength());
        Assert.False(result.GetProperty("hasNext").GetBoolean());
    }

    [Fact]
    public async Task CallTool_CursorPagedQuery_NumericCursor_BoundAsStringAsync()
    {
        // Arrange — a plain cursor is often a number, which the model may send as a JSON number rather than a string.
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var result = await CallToolAsync(client, "articles_list_by_keyset_cursor", """{"limit":2,"cursor":4}""");

        // Assert
        Assert.Equal([5], result.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()));
    }

    /// <summary>Calls a tool and parses the JSON text it returns.</summary>
    private static async Task<JsonElement> CallToolAsync(HttpClient client, string name, string arguments)
    {
        var result = await PostMcpAsync(client, "tools/call", $$"""{"name":"{{name}}","arguments":{{arguments}}}""");
        return JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
    }

    private static async Task<JsonElement> PostMcpAsync(HttpClient client, string method, string parameters)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                $$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{parameters}}}""",
                Encoding.UTF8,
                "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        // Streamable HTTP answers with a single server-sent event whose data line carries the JSON-RPC response.
        var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        var data = body.Split('\n').Select(line => line.Trim()).First(line => line.StartsWith("data:", StringComparison.Ordinal));
        return JsonElement.Parse(data["data:".Length..]).GetProperty("result");
    }

    /// <summary>Signs in the user named by the test user header, which stands in on the wire for a real credential.</summary>
    private sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.TryGetValue(TestUserHeader, out var name) is false)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name!)], TestScheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, TestScheme)));
        }
    }

    /// <summary>Adds the authentication middleware, which the sample application does not have on its own.</summary>
    private sealed class UseAuthenticationStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.UseAuthentication();
                next(app);
            };
    }
}
