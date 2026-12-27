namespace Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;

public class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
    : HttpMessageHandler
{
    public List<CapturedRequest> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        // The request message may be disposed by the sender after sending, so copy what we need right away.
        Requests.Add(
            new CapturedRequest(
                request.Method,
                request.RequestUri!,
                request.Headers.ToDictionary(
                    x => x.Key,
                    x => string.Join(",", x.Value),
                    StringComparer.OrdinalIgnoreCase)));
        return Task.FromResult(responseFactory(request));
    }
}
