using System.Globalization;
using System.IO.Hashing;
using System.Net;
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

    // OSS 的 CRC64 是 CRC-64/XZ：ECMA-182 多项式（Create 内部自己反射）、init 与 xorout 全 1、反射输入输出。
    // Crc64 默认的参数集是正向的 CRC-64/ECMA-182，不是这个变体。
    private static readonly Crc64ParameterSet Crc64Xz = Crc64ParameterSet.Create(
        0x42F0E1EBA9EA3693,
        ulong.MaxValue,
        ulong.MaxValue,
        reflectValues: true);

    /// <inheritdoc />
    public async Task<Stream> GetFileStreamAsync(string filename)
    {
        try
        {
            var file = await client.GetObjectAsync(
                new GetObjectRequest { Bucket = _options.BucketName, Key = filename });
            return file.Body ?? throw new FileNotFoundException(filename);
        }
        catch (OperationException ex) when (IsServiceError(ex, HttpStatusCode.NotFound))
        {
            // SDK 对非 2xx 不返回结果而是抛 OperationException，这里转成 IFileProvider 约定的 FileNotFoundException。
            throw new FileNotFoundException(filename, ex);
        }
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
    public async Task<FileHashes> SaveFileAsync(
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
        // OSS 对写入成功的对象都会返回 ETag，拿不到说明响应不正常。
        if (string.IsNullOrEmpty(response.ETag))
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Save file failed, fileName: {filename}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }

        // PutObject 创建的对象是 Normal 类型，ETag 就是内容的 MD5。
        response.Headers.TryGetValue("x-oss-server-side-encryption", out var serverSideEncryption);
        return new FileHashes(
            response.ETag,
            ToMd5(response.ETag, serverSideEncryption),
            ToCrc64(response.HashCrc64));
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
        return PresignUpload(filename, duration, options, null);
    }

    /// <inheritdoc />
    public Task<PresignedUploadUrl> GetUploadUrlAsync(
        string filename,
        TimeSpan duration,
        SaveFileOptions options,
        string contentMd5)
    {
        return PresignUpload(filename, duration, options, contentMd5);
    }

    /// <inheritdoc />
    public string GetPublicUrl(string filename)
    {
        var scheme = _options.UseHttps ? "https" : "http";
        return $"{scheme}://{_options.BucketName}.{GetPublicHost()}/{EscapeKey(filename)}";
    }

    /// <inheritdoc />
    public async Task<FileMetadata?> GetFileMetadataAsync(
        string filename,
        CancellationToken cancellationToken = default)
    {
        HeadObjectResult head;
        try
        {
            head = await client.HeadObjectAsync(
                new HeadObjectRequest { Bucket = _options.BucketName, Key = filename },
                cancellationToken: cancellationToken);
        }
        catch (OperationException ex) when (IsServiceError(ex, HttpStatusCode.NotFound))
        {
            return null;
        }

        // OSS 对每个对象都会返回 ETag，拿不到说明响应不正常。
        var etag = head.ETag ?? throw new InvalidOperationException(
            $"[{nameof(AliyunOssStorageProvider)}] Get file metadata failed, fileName: {filename}, statusCode: {head.StatusCode}, requestId: {head.RequestId}, message: {head.Status}");
        return new FileMetadata
        {
            ETag = etag,
            Md5 = head.ObjectType == "Normal" ? ToMd5(etag, head.ServerSideEncryption) : null,
            Crc64 = ToCrc64(head.HashCrc64),
            ContentLength = head.ContentLength ?? 0,
            LastModified = DateTimeOffset.TryParseExact(
                head.LastModified,
                "r",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var lastModified)
                ? lastModified
                : null,
            ContentType = head.ContentType,
            CacheControl = head.CacheControl,
            ContentDisposition = head.ContentDisposition,
            ContentEncoding = head.ContentEncoding,
            // 没有用户元数据时 SDK 给的是空字典，这里统一成 null，和 SaveFileOptions.Metadata 保持一致。
            Metadata = head.Metadata is { Count: > 0 } userMetadata
                ? new Dictionary<string, string>(userMetadata, StringComparer.OrdinalIgnoreCase)
                : null
        };
    }

    /// <inheritdoc />
    public async Task<string?> CopyFileAsync(
        string sourceFilename,
        string destinationFilename,
        SaveFileOptions? options = null,
        string? sourceETag = null,
        CancellationToken cancellationToken = default)
    {
        var request = new CopyObjectRequest
        {
            Bucket = _options.BucketName,
            Key = destinationFilename,
            SourceBucket = _options.BucketName,
            SourceKey = sourceFilename,
            IfMatch = sourceETag
        };
        if (options != null)
        {
            // 不带 x-oss-metadata-directive 时元数据连同 ACL 一起从源文件复制；带了 options 就用 REPLACE 以请求里的值替换。
            // 其中 ACL 必须显式下发 default 才会回到跟随 bucket，不下发的话复制的是源文件的 ACL。
            request.MetadataDirective = "REPLACE";
            request.Acl = ToObjectAcl(options.Acl);
            request.ContentType = options.ContentType;
            request.CacheControl = options.CacheControl;
            request.ContentDisposition = options.ContentDisposition;
            request.ContentEncoding = options.ContentEncoding;
            request.Metadata = ToRequestMetadata(options.Metadata);
        }

        try
        {
            var response = await client.CopyObjectAsync(request, cancellationToken: cancellationToken);
            if (string.IsNullOrEmpty(response.ETag))
            {
                throw new InvalidOperationException(
                    $"[{nameof(AliyunOssStorageProvider)}] Copy file failed, sourceFileName: {sourceFilename}, fileName: {destinationFilename}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
            }

            return response.ETag;
        }
        catch (OperationException ex) when (IsServiceError(ex, HttpStatusCode.NotFound))
        {
            if (sourceETag != null)
            {
                // 调用方用 sourceETag 断言了源文件的状态，源文件不存在只是断言不成立，没有复制。
                return null;
            }

            throw new FileNotFoundException(sourceFilename, ex);
        }
        catch (OperationException ex) when (sourceETag != null && IsServiceError(ex, HttpStatusCode.PreconditionFailed))
        {
            // 同上，源文件已被覆盖。
            return null;
        }
    }

    /// <inheritdoc />
    public ulong ComputeCrc64(Stream content)
    {
        var crc = new Crc64(Crc64Xz);
        var buffer = new byte[80 * 1024];
        int read;
        while ((read = content.Read(buffer, 0, buffer.Length)) > 0)
        {
            crc.Append(buffer.AsSpan(0, read));
        }

        return crc.GetCurrentHashAsUInt64();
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
    public async Task<FileHashes> CompleteMultipartUploadAsync(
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
        if (string.IsNullOrEmpty(response.ETag))
        {
            throw new InvalidOperationException(
                $"[{nameof(AliyunOssStorageProvider)}] Complete multipart upload failed, fileName: {filename}, uploadId: {uploadId}, statusCode: {response.StatusCode}, requestId: {response.RequestId}, message: {response.Status}");
        }

        // 分片上传的 ETag 是按分片拼出来的，不是 MD5，OSS 也没有整个文件的 MD5，能拿到的只有 CRC64。
        return new FileHashes(response.ETag, null, ToCrc64(response.HashCrc64));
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

    private Task<PresignedUploadUrl> PresignUpload(
        string filename,
        TimeSpan duration,
        SaveFileOptions options,
        string? contentMd5)
    {
        var request = new PutObjectRequest
        {
            Bucket = _options.BucketName,
            Key = filename,
            Acl = ToRequestAcl(options.Acl),
            CacheControl = options.CacheControl,
            ContentType = options.ContentType,
            ContentDisposition = options.ContentDisposition,
            ContentEncoding = options.ContentEncoding,
            Metadata = ToRequestMetadata(options.Metadata)
        };
        if (contentMd5 != null)
        {
            // Content-MD5 参与签名，上传方必须原样带上，OSS 会拒绝内容与它不一致的上传。
            request.ContentMd5 = ToBase64Md5(contentMd5);
        }

        var link = client.Presign(request, GetExpiration(duration));

        // SDK 只返回参与签名的请求头（x-oss-*、content-type、content-md5 等），Cache-Control 这类头不参与签名，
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

    private static bool IsServiceError(OperationException exception, HttpStatusCode statusCode)
    {
        return exception.InnerException is ServiceException service && service.StatusCode == (int)statusCode;
    }

    private static string ToBase64Md5(string contentMd5)
    {
        // Convert.FromHexString 只校验字符和长度的奇偶，这里要求是 32 个 hex 字符的 MD5，不合格的统一抛 FormatException。
        if (contentMd5.Length != 32)
        {
            throw new FormatException($"[{nameof(AliyunOssStorageProvider)}] {contentMd5} is not a md5 in hex.");
        }

        return Convert.ToBase64String(Convert.FromHexString(contentMd5));
    }

    private static ulong? ToCrc64(string? hashCrc64)
    {
        return ulong.TryParse(hashCrc64, NumberStyles.None, CultureInfo.InvariantCulture, out var crc64) ? crc64 : null;
    }

    // 只对单次 PutObject 上传（Normal）的对象调用：它们的 ETag 才是内容的 MD5，分片上传的 ETag 是按另一套规则生成的，不是 MD5。
    // KMS 加密的对象也不保证 ETag 是 MD5。
    private static string? ToMd5(string etag, string? serverSideEncryption)
    {
        if (serverSideEncryption == "KMS")
        {
            return null;
        }

        var hex = etag.Trim('"');
        return hex.Length == 32 && hex.All(Uri.IsHexDigit) ? hex.ToLowerInvariant() : null;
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
