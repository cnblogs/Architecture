using AlibabaCloud.OSS.V2;
using AlibabaCloud.OSS.V2.Models;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.Ddd.Infrastructure.FileProviders.AliyunOss;

/// <summary>
///     Aliyun OSS implementation of <see cref="IFileDeliveryProvider"/>.
/// </summary>
/// <param name="client">The oss client.</param>
/// <param name="dateTimeProvider">Datetime provider for expiration calculation.</param>
/// <param name="options">The options for oss client.</param>
public class AliyunOssFileDeliveryProvider(
    Client client,
    IDateTimeProvider dateTimeProvider,
    IOptions<AliyunOssOptions> options)
    : IFileDeliveryProvider
{
    private readonly AliyunOssOptions _options = options.Value;

    /// <inheritdoc />
    public Task<string> GetDownloadUrlAsync(string filename, TimeSpan duration)
    {
        return Task.FromResult(
            Presign(new GetObjectRequest { Bucket = _options.BucketName, Key = filename }, duration));
    }

    /// <inheritdoc />
    public Task<string> GetDownloadUrlAsync(string filename, TimeSpan duration, string downloadFileName)
    {
        if (string.IsNullOrEmpty(downloadFileName))
        {
            return GetDownloadUrlAsync(filename, duration);
        }

        return Task.FromResult(
            Presign(
                new GetObjectRequest
                {
                    Bucket = _options.BucketName,
                    Key = filename,
                    ResponseContentDisposition = $"attachment; filename*=UTF-8''{Uri.EscapeDataString(downloadFileName)}"
                },
                duration));
    }

    /// <inheritdoc />
    public async Task SetFileAclAsync(string filename, FileAcl acl, CancellationToken cancellationToken = default)
    {
        var response = await client.PutObjectAclAsync(
            new PutObjectAclRequest { Bucket = _options.BucketName, Key = filename, Acl = ToObjectAcl(acl) },
            cancellationToken: cancellationToken);
        if (response.StatusCode >= 400)
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssFileDeliveryProvider)}] Set file acl failed, fileName: {filename}, acl: {acl}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }
    }

    private string Presign(GetObjectRequest request, TimeSpan duration)
    {
        // SDK 忽略 Kind、把传入的时间直接当作 UTC，用本地时钟的 DateTime 会差出一个时区偏移。
        var link = client.Presign(request, dateTimeProvider.Now().UtcDateTime.Add(duration));
        if (string.IsNullOrEmpty(link.Url))
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssFileDeliveryProvider)}] Generate presigned link failed for {request.Key}");
        }

        return link.Url;
    }

    private static string ToObjectAcl(FileAcl acl)
    {
        // 与 SDK 中 ObjectAclType 的取值一一对应，请求上的 Acl 是字符串，SDK 没有提供枚举到字符串的转换。
        return acl switch
        {
            FileAcl.Private => "private",
            FileAcl.PublicRead => "public-read",
            FileAcl.Default => "default",
            _ => throw new ArgumentOutOfRangeException(nameof(acl), acl, "Unknown file acl.")
        };
    }
}
