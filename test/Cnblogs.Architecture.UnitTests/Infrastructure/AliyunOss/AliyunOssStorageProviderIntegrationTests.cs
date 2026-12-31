using System.Net;
using System.Security.Cryptography;
using AlibabaCloud.OSS.V2;
using AlibabaCloud.OSS.V2.Models;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.FileProviders.AliyunOss;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cnblogs.Architecture.UnitTests.Infrastructure.AliyunOss;

// Every test works under its own prefix of the bucket, which is removed again when the test is done, also when it failed halfway.
public sealed class AliyunOssStorageProviderIntegrationTests : IAsyncLifetime
{
    private const string TestPrefix = "cnblogs-architecture-tests/";

    private static readonly HttpClient Http = new();

    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;
    private readonly IObjectStorageProvider _storage;
    private readonly Client _client;
    private readonly string _bucket = AliyunOssTestEnvironment.Bucket!;
    private readonly string _prefix = TestPrefix + Guid.NewGuid().ToString("N") + "/";

    public AliyunOssStorageProviderIntegrationTests()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ossClient:AccessKeyId"] = AliyunOssTestEnvironment.AccessKeyId,
                ["ossClient:AccessKeySecret"] = AliyunOssTestEnvironment.AccessKeySecret,
                ["ossClient:BucketName"] = AliyunOssTestEnvironment.Bucket,
                ["ossClient:Region"] = AliyunOssTestEnvironment.Region,
                ["ossClient:UseHttps"] = "true"
            }).Build();
        _services = new ServiceCollection().AddCqrs().AddDefaultDateTimeAndRandomProvider()
            .AddAliyunOssFileProviders(configuration).Services.BuildServiceProvider();
        _scope = _services.CreateScope();
        _storage = _scope.ServiceProvider.GetRequiredService<IObjectStorageProvider>();
        _client = _scope.ServiceProvider.GetRequiredService<Client>();
    }

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        var objects = await _client.ListObjectsV2Async(new ListObjectsV2Request { Bucket = _bucket, Prefix = _prefix });
        var keys = (objects.Contents ?? []).Select(x => x.Key!).ToList();
        if (keys.Count > 0)
        {
            await _client.DeleteMultipleObjectsAsync(new DeleteMultipleObjectsRequest
            {
                Bucket = _bucket,
                Objects = keys.Select(x => new DeleteObject { Key = x }).ToList()
            });
        }

        // A multipart upload that was given up holds its parts until it is aborted.
        var uploads = await _client.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { Bucket = _bucket, Prefix = _prefix });
        foreach (var upload in uploads.Uploads ?? [])
        {
            await _client.AbortMultipartUploadAsync(
                new AbortMultipartUploadRequest { Bucket = _bucket, Key = upload.Key, UploadId = upload.UploadId });
        }

        _scope.Dispose();
        await _services.DisposeAsync();
    }

    [AliyunOssFact]
    public async Task SaveFileAsync_ThenGetFileMetadataAsync_ReturnsMd5AndCrc64Async()
    {
        // Arrange
        var content = RandomNumberGenerator.GetBytes(10_000);
        var filename = _prefix + "a.bin";

        // Act
        var hashes = await SavePublicImageAsync(filename, content);
        var metadata = await _storage.GetFileMetadataAsync(filename);

        // Assert — a file stored with a single PutObject carries the md5 of the content as its etag
        Assert.NotNull(metadata);
        Assert.Equal(Md5Hex(content).ToUpperInvariant(), metadata.ETag.Trim('"'));
        Assert.Equal(Md5Hex(content), metadata.Md5);
        Assert.Equal(_storage.ComputeCrc64(new MemoryStream(content)), metadata.Crc64);
        Assert.Equal(content.LongLength, metadata.ContentLength);
        Assert.Equal("image/png", metadata.ContentType);
        Assert.Equal("catalog", metadata.Metadata!["owner"]);
        Assert.NotNull(metadata.LastModified);
        Assert.Equal(content, await _storage.GetFileBytesAsync(filename));
        // The hashes returned by the save are the ones read back afterwards, so the file can be indexed without reading them back
        Assert.Equal(new FileHashes(metadata.ETag, metadata.Md5, metadata.Crc64), hashes);
    }

    [AliyunOssFact]
    public async Task MultipartUpload_ThenGetFileMetadataAsync_Md5IsNullAsync()
    {
        // Arrange — two parts of the minimum size and a smaller last one
        var content = RandomNumberGenerator.GetBytes(2 * 102_400 + 5_000);
        var filename = _prefix + "multi.bin";
        var options = new SaveFileOptions { Acl = FileAcl.PublicRead, ContentType = "application/octet-stream" };
        var uploadId = await _storage.InitiateMultipartUploadAsync(filename, options);
        var urls = await _storage.GetPartUploadUrlsAsync(filename, uploadId, 1, 3, TimeSpan.FromHours(1));

        // Act
        var parts = new List<UploadedPart>();
        var offset = 0;
        foreach (var url in urls)
        {
            var size = url.PartNumber < 3 ? 102_400 : 5_000;
            var response = await Http.PutAsync(url.Url, new ByteArrayContent(content, offset, size));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            parts.Add(new UploadedPart(url.PartNumber, response.Headers.ETag!.Tag));
            offset += size;
        }

        var hashes = await _storage.CompleteMultipartUploadAsync(filename, uploadId, parts, options);
        var metadata = await _storage.GetFileMetadataAsync(filename);

        // Assert — the etag of a multipart upload is built from the part etags, it is not an md5, the crc64 is of the whole content
        Assert.NotNull(metadata);
        Assert.EndsWith("-3\"", metadata.ETag);
        Assert.Null(metadata.Md5);
        Assert.Equal(_storage.ComputeCrc64(new MemoryStream(content)), metadata.Crc64);
        Assert.Equal(content.LongLength, metadata.ContentLength);
        Assert.Equal(content, await _storage.GetFileBytesAsync(filename));
        // The complete response already carries the etag and the crc64, there is no md5 to expect for a file uploaded in parts
        Assert.Equal(new FileHashes(metadata.ETag, null, metadata.Crc64), hashes);
    }

    [AliyunOssFact]
    public async Task GetFileMetadataAsync_FileMissing_ReturnsNullAsync()
    {
        Assert.Null(await _storage.GetFileMetadataAsync(_prefix + "missing.bin"));
    }

    [AliyunOssFact]
    public async Task GetFileStreamAsync_FileMissing_ThrowsFileNotFoundExceptionAsync()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => _storage.GetFileStreamAsync(_prefix + "missing.bin"));
    }

    [AliyunOssFact]
    public async Task GetUploadUrlAsync_WithContentMd5_StorageRejectsMismatchingContentAsync()
    {
        // Arrange
        var content = RandomNumberGenerator.GetBytes(5_000);
        var md5 = Md5Hex(content);
        var filename = _prefix + "presigned.png";
        var upload = await _storage.GetUploadUrlAsync(
            filename,
            TimeSpan.FromHours(1),
            new SaveFileOptions
            {
                Acl = FileAcl.PublicRead,
                ContentType = "image/png",
                CacheControl = "private",
                Metadata = new Dictionary<string, string> { ["owner"] = "presign" }
            },
            md5);

        // Act
        var rejected = await PutPresigned(upload, RandomNumberGenerator.GetBytes(5_000));
        var rejectedBody = await rejected.Content.ReadAsStringAsync();
        var accepted = await PutPresigned(upload, content);

        // Assert — the storage verifies the content against the signed md5, so a file uploaded through this url always has the md5 the caller declared
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("InvalidDigest", rejectedBody);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var metadata = await _storage.GetFileMetadataAsync(filename);
        Assert.NotNull(metadata);
        Assert.Equal(md5, metadata.Md5);
        Assert.Equal("image/png", metadata.ContentType);
        Assert.Equal("presign", metadata.Metadata!["owner"]);
    }

    [AliyunOssFact]
    public async Task GetUploadUrlAsync_WithContentMd5_HeaderIsRequiredAsync()
    {
        // Arrange
        var content = RandomNumberGenerator.GetBytes(5_000);
        var filename = _prefix + "presigned.png";
        var upload = await _storage.GetUploadUrlAsync(filename, TimeSpan.FromHours(1), new SaveFileOptions(), Md5Hex(content));

        // Act
        var response = await PutPresigned(upload, content, false);
        var body = await response.Content.ReadAsStringAsync();

        // Assert — Content-MD5 takes part in the signature, an upload without it is refused before the content is stored
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("SignatureDoesNotMatch", body);
        Assert.Null(await _storage.GetFileMetadataAsync(filename));
    }

    [AliyunOssFact]
    public async Task CopyFileAsync_WithoutOptions_CopiesMetadataAndAclAsync()
    {
        // Arrange
        var content = RandomNumberGenerator.GetBytes(1_000);
        var source = _prefix + "source.png";
        var destination = _prefix + "copy.png";
        await SavePublicImageAsync(source, content);

        // Act
        var etag = await _storage.CopyFileAsync(source, destination);

        // Assert — nothing changes but the filename
        var sourceMetadata = await _storage.GetFileMetadataAsync(source);
        var destinationMetadata = await _storage.GetFileMetadataAsync(destination);
        Assert.NotNull(sourceMetadata);
        Assert.NotNull(destinationMetadata);
        Assert.Equal(sourceMetadata.ETag, destinationMetadata.ETag);
        Assert.Equal(destinationMetadata.ETag, etag);
        Assert.Equal(sourceMetadata.Md5, destinationMetadata.Md5);
        Assert.Equal(sourceMetadata.Crc64, destinationMetadata.Crc64);
        Assert.Equal("image/png", destinationMetadata.ContentType);
        Assert.Equal("catalog", destinationMetadata.Metadata!["owner"]);
        Assert.Equal("public-read", await GetAclAsync(destination));
        Assert.Equal(content, await _storage.GetFileBytesAsync(destination));
    }

    [AliyunOssFact]
    public async Task CopyFileAsync_WithOptions_ReplacesMetadataAndAclAsync()
    {
        // Arrange
        var content = RandomNumberGenerator.GetBytes(1_000);
        var source = _prefix + "source.png";
        var destination = _prefix + "copy.png";
        await SavePublicImageAsync(source, content);
        var options = new SaveFileOptions
        {
            Acl = FileAcl.Default,
            CacheControl = "public",
            Metadata = new Dictionary<string, string> { ["src"] = "copy" }
        };

        // Act
        await _storage.CopyFileAsync(source, destination, options);

        // Assert — the given headers replace the ones of the source, a null content type keeps the one of the source, and Default follows the bucket acl again
        var metadata = await _storage.GetFileMetadataAsync(destination);
        Assert.NotNull(metadata);
        Assert.Equal("image/png", metadata.ContentType);
        Assert.Equal("public", metadata.CacheControl);
        Assert.Equal("copy", metadata.Metadata!["src"]);
        Assert.False(metadata.Metadata!.ContainsKey("owner"));
        Assert.Equal("default", await GetAclAsync(destination));
    }

    [AliyunOssFact]
    public async Task CopyFileAsync_WithSourceETag_ReturnsNullWhenSourceWasOverwrittenAsync()
    {
        // Arrange
        var source = _prefix + "source.bin";
        var destination = _prefix + "copy.bin";
        await _storage.SaveFileAsync(source, RandomNumberGenerator.GetBytes(1_000));
        var staleETag = (await _storage.GetFileMetadataAsync(source))!.ETag;
        var replacement = RandomNumberGenerator.GetBytes(2_000);
        await _storage.SaveFileAsync(source, replacement);
        var currentETag = (await _storage.GetFileMetadataAsync(source))!.ETag;

        // Act
        var stale = await _storage.CopyFileAsync(source, destination, null, staleETag);
        var metadataAfterStaleCopy = await _storage.GetFileMetadataAsync(destination);
        var current = await _storage.CopyFileAsync(source, destination, null, currentETag);

        // Assert — the stale assertion copies nothing, so an index entry that is out of date never produces a wrong file
        Assert.Null(stale);
        Assert.Null(metadataAfterStaleCopy);
        Assert.NotNull(current);
        Assert.Equal(current, (await _storage.GetFileMetadataAsync(destination))!.ETag);
        Assert.Equal(replacement, await _storage.GetFileBytesAsync(destination));
    }

    [AliyunOssFact]
    public async Task CopyFileAsync_SourceMissing_ThrowsFileNotFoundExceptionAsync()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(
            () => _storage.CopyFileAsync(_prefix + "missing.bin", _prefix + "copy.bin"));
    }

    private async Task<FileHashes> SavePublicImageAsync(string filename, byte[] content)
    {
        return await _storage.SaveFileAsync(
            filename,
            new MemoryStream(content),
            new SaveFileOptions
            {
                Acl = FileAcl.PublicRead,
                ContentType = "image/png",
                Metadata = new Dictionary<string, string> { ["owner"] = "catalog" }
            });
    }

    // Sends the upload the way a browser does, with every header the presigned url asks for.
    private async Task<HttpResponseMessage> PutPresigned(PresignedUploadUrl upload, byte[] content, bool withMd5Header = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, upload.Url);
        request.Content = new ByteArrayContent(content);
        foreach (var (name, value) in upload.Headers)
        {
            if (name.Equals("Content-MD5", StringComparison.OrdinalIgnoreCase) && withMd5Header == false)
            {
                continue;
            }

            // .NET splits the headers of a request into request and content headers, try both.
            var added = request.Headers.TryAddWithoutValidation(name, value)
                        || request.Content.Headers.TryAddWithoutValidation(name, value);
            Assert.True(added, $"{name} is not a valid request or content header.");
        }

        return await Http.SendAsync(request);
    }

    private async Task<string> GetAclAsync(string filename)
    {
        var acl = await _client.GetObjectAclAsync(new GetObjectAclRequest { Bucket = _bucket, Key = filename });
        return acl.Acl!;
    }

    private static string Md5Hex(byte[] content)
    {
        return Convert.ToHexString(MD5.HashData(content)).ToLowerInvariant();
    }
}
