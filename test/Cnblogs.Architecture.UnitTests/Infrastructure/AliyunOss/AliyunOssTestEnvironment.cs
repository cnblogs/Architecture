namespace Cnblogs.Architecture.UnitTests.Infrastructure.AliyunOss;

// The bucket the OSS integration tests run against. Everything comes from the environment, so no credential is kept in the repo.
public static class AliyunOssTestEnvironment
{
    public static string? AccessKeyId => Environment.GetEnvironmentVariable("OSS_ACCESS_KEY_ID");

    public static string? AccessKeySecret => Environment.GetEnvironmentVariable("OSS_ACCESS_KEY_SECRET");

    public static string? Bucket => Environment.GetEnvironmentVariable("OSS_BUCKET");

    public static string Region => Environment.GetEnvironmentVariable("OSS_REGION") ?? "cn-hangzhou";

    public static bool IsConfigured =>
        string.IsNullOrEmpty(AccessKeyId) == false
        && string.IsNullOrEmpty(AccessKeySecret) == false
        && string.IsNullOrEmpty(Bucket) == false;
}
