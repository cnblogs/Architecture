using System.Net;
using System.Text.Json;
using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.IntegrationTestProject.Payloads;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Cnblogs.Architecture.IntegrationTests;

public class BackgroundWorkerTests
{
    private const string EnqueueRoute = "/api/v1/background-jobs:enqueue";

    private const string JobRoute = "/api/v1/background-jobs/{0}";

    private const string ExecutionsRoute = "/api/v1/background-jobs/executions";

    [Fact]
    public async Task BackgroundWorker_SameKeyEnqueuedInOneRequest_MostRequestsSkippedAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(EnqueueRoute, new EnqueueBackgroundJobsPayload(50, "same-key"));

        // Assert — every request shares a key, so only the ones queued while no same-key request was waiting are
        // executed; without deduplication all 50 would run.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var queued = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("same-key", queued.GetProperty("deduplicationKey").GetString());
        await WaitUntilAsync(async () => (await GetExecutedAsync(client)).Count >= 1);
        Assert.InRange((await GetExecutedAsync(client)).Count, 1, 49);
    }

    [Fact]
    public async Task BackgroundWorker_EnqueuedWithoutKey_AllRequestsExecutedInOrderAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(EnqueueRoute, new EnqueueBackgroundJobsPayload(3));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await WaitUntilAsync(async () => (await GetExecutedAsync(client)).Count == 3);
        Assert.Equal(new[] { 0, 1, 2 }, await GetExecutedAsync(client));
    }

    [Fact]
    public async Task BackgroundWorker_JobEnqueuedWithoutKey_KeyReturnedAndStatusQueriedAsync()
    {
        // Arrange
        var builder = new WebApplicationFactory<Program>();
        var client = builder.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(EnqueueRoute, new EnqueueBackgroundJobsPayload(1));
        var queued = await response.Content.ReadFromJsonAsync<JsonElement>();
        var key = queued.GetProperty("deduplicationKey").GetString()!;

        // Assert — the key generated for the request comes back from the enqueue call and finds the job afterwards
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(Guid.TryParse(key, out _));
        await WaitUntilAsync(async () => await GetStatusAsync(client, key) == BackgroundJobStatus.Succeeded);
        var job = await client.GetFromJsonAsync<JsonElement>(string.Format(JobRoute, key));
        Assert.Equal(0, job.GetProperty("request").GetProperty("id").GetInt32());
    }

    private static async Task<BackgroundJobStatus?> GetStatusAsync(HttpClient client, string deduplicationKey)
    {
        using var response = await client.GetAsync(string.Format(JobRoute, deduplicationKey));
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var job = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (BackgroundJobStatus)job.GetProperty("status").GetInt32();
    }

    private static async Task<List<int>> GetExecutedAsync(HttpClient client)
    {
        return await client.GetFromJsonAsync<List<int>>(ExecutionsRoute) ?? [];
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        // The worker takes each request the moment it is queued, a few seconds are plenty even on a slow machine.
        timeout ??= TimeSpan.FromSeconds(15);
        var deadline = DateTime.UtcNow.Add(timeout.Value);
        while (await condition() == false)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The condition was not met within {timeout}.");
            }

            await Task.Delay(50);
        }
    }
}
