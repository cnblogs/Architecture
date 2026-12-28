namespace Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;

public class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
    : HttpMessageHandler
{
    public List<CapturedRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        // The request message may be disposed by the sender after sending, so copy what we need right away.
        // Content headers (like Content-Type) live on the content, merge them into the same dictionary.
        var headers = request.Headers.ToDictionary(
            x => x.Key,
            x => string.Join(",", x.Value),
            StringComparer.OrdinalIgnoreCase);
        if (request.Content != null)
        {
            foreach (var (key, values) in request.Content.Headers)
            {
                headers[key] = string.Join(",", values);
            }
        }

        Requests.Add(
            new CapturedRequest(
                request.Method,
                request.RequestUri!,
                headers,
                request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
        return responseFactory(request);
    }
}
