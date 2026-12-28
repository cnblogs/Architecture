using AlibabaCloud.OSS.V2;
using AlibabaCloud.OSS.V2.Models;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Microsoft.Extensions.Options;

namespace Cnblogs.Architecture.Ddd.Infrastructure.FileProviders.AliyunOss;

/// <summary>
///     Aliyun OSS implementation of <see cref="IObjectStorageProvider"/>.
/// </summary>
/// <param name="client">The oss client.</param>
/// <param name="dateTimeProvider">Datetime provider for expiration calculation.</param>
/// <param name="options">The options for oss client.</param>
public class AliyunOssStorageProvider(
    Client client,
    IDateTimeProvider dateTimeProvider,
    IOptions<AliyunOssOptions> options)
    : IObjectStorageProvider
{
    private readonly AliyunOssOptions _options = options.Value;

    /// <inheritdoc />
    public async Task<Stream> GetFileStreamAsync(string filename)
    {
        var file = await client.GetObjectAsync(
            new GetObjectRequest { Bucket = _options.BucketName, Key = filename });
        if (file.StatusCode == 404)
        {
            throw new FileNotFoundException(filename);
        }

        return file.Body ?? throw new FileNotFoundException(filename);
    }

    /// <inheritdoc />
    public async Task<byte[]> GetFileBytesAsync(string filename)
    {
        await using var stream = await GetFileStreamAsync(filename);
        using var memoryStream = new MemoryStream();
        await stream.CopyToAsync(memoryStream);
        return memoryStream.ToArray();
    }

    /// <inheritdoc />
    public Task SaveFileAsync(string filename, Stream filestream)
    {
        return SaveFileAsync(filename, filestream, new SaveFileOptions());
    }

    /// <inheritdoc />
    public async Task SaveFileAsync(string filename, byte[] bytes)
    {
        var stream = new MemoryStream(bytes);
        await SaveFileAsync(filename, stream);
    }

    /// <inheritdoc />
    public async Task SaveFileAsync(
        string filename,
        Stream filestream,
        SaveFileOptions options,
        CancellationToken cancellationToken = default)
    {
        var response = await client.PutObjectAsync(
            new PutObjectRequest
            {
                Bucket = _options.BucketName,
                Key = filename,
                Body = filestream,
                Acl = ToRequestAcl(options.Acl),
                CacheControl = options.CacheControl,
                ContentType = options.ContentType,
                ContentDisposition = options.ContentDisposition,
                ContentEncoding = options.ContentEncoding,
                Metadata = ToRequestMetadata(options.Metadata)
            },
            cancellationToken: cancellationToken);
        if (response.StatusCode >= 400)
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Save file failed, fileName: {filename}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }
    }

    /// <inheritdoc />
    public Task<bool> FileExistsAsync(string filename)
    {
        return client.IsObjectExistAsync(_options.BucketName, filename);
    }

    /// <inheritdoc />
    public async Task DeleteFilesAsync(IList<string> filenames)
    {
        var requests = filenames.Select(x => new DeleteObject() { Key = x }).ToList();
        var response = await client.DeleteMultipleObjectsAsync(
            new DeleteMultipleObjectsRequest() { Bucket = _options.BucketName, Objects = requests });
        if (response.StatusCode >= 400)
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Delete files failed, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }
    }

    /// <inheritdoc />
    public async Task DeleteFileAsync(string filename)
    {
        var response = await client.DeleteObjectAsync(
            new DeleteObjectRequest { Bucket = _options.BucketName, Key = filename });
        if (response.StatusCode >= 400)
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Delete file failed, fileName: {filename}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }
    }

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
                $"[{nameof(AliyunOssStorageProvider)}] Set file acl failed, fileName: {filename}, acl: {acl}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }
    }

    /// <inheritdoc />
    public Task<string> GetPresignedUrlAsync(string filename, TimeSpan duration, PresignedUrlOptions? options = null)
    {
        return Task.FromResult(
            Presign(
                new GetObjectRequest
                {
                    Bucket = _options.BucketName,
                    Key = filename,
                    ResponseContentType = options?.ContentType,
                    ResponseCacheControl = options?.CacheControl,
                    ResponseContentDisposition = options?.ContentDisposition,
                    ResponseContentEncoding = options?.ContentEncoding,
                    ResponseContentLanguage = options?.ContentLanguage
                },
                duration));
    }

    /// <inheritdoc />
    public Task<PresignedUploadUrl> GetUploadUrlAsync(string filename, TimeSpan duration, SaveFileOptions options)
    {
        var link = client.Presign(
            new PutObjectRequest
            {
                Bucket = _options.BucketName,
                Key = filename,
                Acl = ToRequestAcl(options.Acl),
                CacheControl = options.CacheControl,
                ContentType = options.ContentType,
                ContentDisposition = options.ContentDisposition,
                ContentEncoding = options.ContentEncoding,
                Metadata = ToRequestMetadata(options.Metadata)
            },
            GetExpiration(duration));

        // SDK 只返回参与签名的请求头（x-oss-*、content-type 等），Cache-Control 这类头不参与签名，
        // 但对象的元数据要靠它写入，所以把两者合起来交给调用方，上传时一并带上。
        var headers = ToMetadataHeaders(options);
        if (link.SignedHeaders != null)
        {
            foreach (var (key, value) in link.SignedHeaders)
            {
                headers[key] = value;
            }
        }

        return Task.FromResult(new PresignedUploadUrl(GetUrl(link, filename), headers));
    }

    /// <inheritdoc />
    public string GetPublicUrl(string filename)
    {
        var scheme = _options.UseHttps ? "https" : "http";
        return $"{scheme}://{_options.BucketName}.{GetPublicHost()}/{EscapeKey(filename)}";
    }

    /// <inheritdoc />
    public async Task<string> InitiateMultipartUploadAsync(
        string filename,
        SaveFileOptions options,
        CancellationToken cancellationToken = default)
    {
        // 发起分片上传的请求不支持 ACL，ACL 在合并分片时下发。
        var response = await client.InitiateMultipartUploadAsync(
            new InitiateMultipartUploadRequest
            {
                Bucket = _options.BucketName,
                Key = filename,
                CacheControl = options.CacheControl,
                ContentType = options.ContentType,
                ContentDisposition = options.ContentDisposition,
                ContentEncoding = options.ContentEncoding,
                Metadata = ToRequestMetadata(options.Metadata)
            },
            cancellationToken: cancellationToken);
        if (response.StatusCode >= 400 || string.IsNullOrEmpty(response.UploadId))
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Initiate multipart upload failed, fileName: {filename}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }

        return response.UploadId;
    }

    /// <inheritdoc />
    public Task<IList<PresignedPartUrl>> GetPartUploadUrlsAsync(
        string filename,
        string uploadId,
        int startPartNumber,
        int partCount,
        TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startPartNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(partCount, 1);
        var expiration = GetExpiration(duration);
        var urls = Enumerable.Range(startPartNumber, partCount)
            .Select(partNumber => new PresignedPartUrl(
                partNumber,
                GetUrl(
                    client.Presign(
                        new UploadPartRequest
                        {
                            Bucket = _options.BucketName,
                            Key = filename,
                            UploadId = uploadId,
                            PartNumber = partNumber
                        },
                        expiration),
                    filename)))
            .ToList();
        return Task.FromResult<IList<PresignedPartUrl>>(urls);
    }

    /// <inheritdoc />
    public async Task CompleteMultipartUploadAsync(
        string filename,
        string uploadId,
        IList<UploadedPart> parts,
        SaveFileOptions options,
        CancellationToken cancellationToken = default)
    {
        var response = await client.CompleteMultipartUploadAsync(
            new CompleteMultipartUploadRequest
            {
                Bucket = _options.BucketName,
                Key = filename,
                UploadId = uploadId,
                Acl = ToRequestAcl(options.Acl),
                CompleteMultipartUpload = new CompleteMultipartUpload
                {
                    Parts = parts
                        .Select(x => new UploadPart { PartNumber = x.PartNumber, ETag = x.ETag })
                        .ToList()
                }
            },
            cancellationToken: cancellationToken);
        if (response.StatusCode >= 400)
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Complete multipart upload failed, fileName: {filename}, uploadId: {uploadId}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }
    }

    /// <inheritdoc />
    public async Task AbortMultipartUploadAsync(
        string filename,
        string uploadId,
        CancellationToken cancellationToken = default)
    {
        var response = await client.AbortMultipartUploadAsync(
            new AbortMultipartUploadRequest { Bucket = _options.BucketName, Key = filename, UploadId = uploadId },
            cancellationToken: cancellationToken);
        if (response.StatusCode >= 400)
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Abort multipart upload failed, fileName: {filename}, uploadId: {uploadId}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }
    }

    private string Presign(GetObjectRequest request, TimeSpan duration)
    {
        return GetUrl(client.Presign(request, GetExpiration(duration)), request.Key);
    }

    private DateTime GetExpiration(TimeSpan duration)
    {
        // SDK 忽略 Kind、把传入的时间直接当作 UTC，用本地时钟的 DateTime 会差出一个时区偏移。
        return dateTimeProvider.Now().UtcDateTime.Add(duration);
    }

    private static string GetUrl(PresignResult link, string? filename)
    {
        if (string.IsNullOrEmpty(link.Url))
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Generate presigned link failed for {filename}");
        }

        return link.Url;
    }

    private string GetPublicHost()
    {
        var endpoint = _options.Endpoint?.Trim();
        if (string.IsNullOrWhiteSpace(endpoint) == false)
        {
            // endpoint 可能带协议（https://oss-example.com），也可能只是一个域名，带上端口。
            return endpoint.Contains("://") && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
                ? uri.Authority
                : endpoint;
        }

        // 没有指定 endpoint 时 SDK 按 region 选公网 endpoint，这里保持一致。
        return _options.UseAccelerateEndpoint
            ? "oss-accelerate.aliyuncs.com"
            : $"oss-{_options.Region}.aliyuncs.com";
    }

    private static string EscapeKey(string filename)
    {
        return string.Join('/', filename.Split('/').Select(Uri.EscapeDataString));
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

    private static string? ToRequestAcl(FileAcl acl)
    {
        // 写入对象时 Default 不下发，对象跟随 bucket 的权限。
        return acl == FileAcl.Default ? null : ToObjectAcl(acl);
    }

    private static IDictionary<string, string>? ToRequestMetadata(IReadOnlyDictionary<string, string>? metadata)
    {
        return metadata == null ? null : new Dictionary<string, string>(metadata, StringComparer.OrdinalIgnoreCase);
    }

    // 与写入请求上的同名属性一一对应，预签名上传时这些请求头由调用方自己带。
    private static Dictionary<string, string> ToMetadataHeaders(SaveFileOptions options)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var acl = ToRequestAcl(options.Acl);
        if (acl != null)
        {
            headers["x-oss-object-acl"] = acl;
        }

        if (options.CacheControl != null)
        {
            headers["Cache-Control"] = options.CacheControl;
        }

        if (options.ContentType != null)
        {
            headers["Content-Type"] = options.ContentType;
        }

        if (options.ContentDisposition != null)
        {
            headers["Content-Disposition"] = options.ContentDisposition;
        }

        if (options.ContentEncoding != null)
        {
            headers["Content-Encoding"] = options.ContentEncoding;
        }

        if (options.Metadata != null)
        {
            foreach (var (key, value) in options.Metadata)
            {
                headers[$"x-oss-meta-{key}"] = value;
            }
        }

        return headers;
    }
}
