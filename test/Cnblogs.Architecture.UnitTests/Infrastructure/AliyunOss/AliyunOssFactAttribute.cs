namespace Cnblogs.Architecture.UnitTests.Infrastructure.AliyunOss;

// A fact that runs against the real bucket described by AliyunOssTestEnvironment, it is skipped when that is not configured.
public sealed class AliyunOssFactAttribute : FactAttribute
{
    public AliyunOssFactAttribute()
    {
        if (AliyunOssTestEnvironment.IsConfigured == false)
        {
            Skip = "Set OSS_ACCESS_KEY_ID, OSS_ACCESS_KEY_SECRET and OSS_BUCKET to run against a real OSS bucket.";
        }
    }
}
