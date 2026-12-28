namespace Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;

public record CapturedRequest(
    HttpMethod Method,
    Uri Uri,
    IReadOnlyDictionary<string, string> Headers,
    string? Body);
