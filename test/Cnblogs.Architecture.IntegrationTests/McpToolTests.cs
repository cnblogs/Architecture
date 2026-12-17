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
