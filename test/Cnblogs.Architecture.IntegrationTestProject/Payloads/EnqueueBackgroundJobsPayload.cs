namespace Cnblogs.Architecture.IntegrationTestProject.Payloads;

public record EnqueueBackgroundJobsPayload(int Count, string? Key = null);
