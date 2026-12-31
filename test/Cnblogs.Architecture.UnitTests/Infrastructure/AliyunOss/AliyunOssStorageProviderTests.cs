using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using AlibabaCloud.OSS.V2;
using AlibabaCloud.OSS.V2.Credentials;
using AlibabaCloud.OSS.V2.Internal;
using AlibabaCloud.OSS.V2.Transport;
using Cnblogs.Architecture.Ddd.Domain.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.FileProviders.AliyunOss;
using Cnblogs.Architecture.UnitTests.Infrastructure.FakeObjects;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Cnblogs.Architecture.UnitTests.Infrastructure.AliyunOss;

public class AliyunOssStorageProviderTests
{
    private const string InitiateMultipartUploadResponse = """
        <?xml version="1.0" encoding="UTF-8"?>
        <InitiateMultipartUploadResult>
            <Bucket>bucket</Bucket>
            <Key>images/a.png</Key>
            <UploadId>upload-1</UploadId>
        </InitiateMultipartUploadResult>
        """;

    private const string CompleteMultipartUploadResponse = """
        <?xml version="1.0" encoding="UTF-8"?>
        <CompleteMultipartUploadResult>
            <Location>https://bucket.oss-cn-hangzhou.aliyuncs.com/images/a.png</Location>
            <Bucket>bucket</Bucket>
            <Key>images/a.png</Key>
            <ETag>"D2B2A1C3"</ETag>
        </CompleteMultipartUploadResult>
        """;

    [Theory]
    [InlineData(FileAcl.Private, "private")]
    [InlineData(FileAcl.PublicRead, "public-read")]
    [InlineData(FileAcl.Default, "default")]
    public async Task SetFileAclAsync_AclMapped_SendsPutObjectAclAsync(FileAcl acl, string expectedAcl)
    {
        // Arrange
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var provider = CreateProvider(handler);

        // Act
        await provider.SetFileAclAsync("images/logo.png", acl);

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("/images/logo.png", request.Uri.AbsolutePath);
        Assert.Contains("acl", request.Uri.Query);
        Assert.Equal(expectedAcl, request.Headers["x-oss-object-acl"]);
    }

    [Fact]
    public async Task GetDownloadUrlAsync_WithDownloadFileName_UrlContainsAttachmentDispositionAsync()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var url = await provider.GetDownloadUrlAsync("images/logo.png", TimeSpan.FromHours(1), "产品手册 v2.pdf");

        // Assert
        var uri = new Uri(url);
        Assert.Equal("/images/logo.png", uri.AbsolutePath);
        Assert.Equal(
            "attachment; filename*=UTF-8''%E4%BA%A7%E5%93%81%E6%89%8B%E5%86%8C%20v2.pdf",
            HttpUtility.ParseQueryString(uri.Query)["response-content-disposition"]);
    }

    [Fact]
    public async Task GetDownloadUrlAsync_EmptyDownloadFileName_SameAsTwoArgsAsync()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var url = await provider.GetDownloadUrlAsync("images/logo.png", TimeSpan.FromHours(1), string.Empty);
        var twoArgsUrl = await provider.GetDownloadUrlAsync("images/logo.png", TimeSpan.FromHours(1));

        // Assert
        Assert.Equal(twoArgsUrl, url);
        Assert.DoesNotContain("response-content-disposition", url);
    }

    [Fact]
    public async Task GetDownloadUrlAsync_NonUtcOffsetNow_ExpiresAfterDurationAsync()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var duration = TimeSpan.FromHours(3);

        // Act
        var url = await provider.GetDownloadUrlAsync("images/logo.png", duration);

        // Assert — the sdk signs with the real clock and takes the expiration as utc, the +08:00 offset must not add 8 hours
        var query = HttpUtility.ParseQueryString(new Uri(url).Query);
        Assert.InRange(double.Parse(query["x-oss-expires"]!), duration.TotalSeconds - 5, duration.TotalSeconds + 1);
    }

    [Fact]
    public async Task GetPresignedUrlAsync_WithResponseHeaders_UrlContainsResponseOverridesAsync()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var options = new PresignedUrlOptions { ContentDisposition = "inline", CacheControl = "private" };

        // Act
        var url = await provider.GetPresignedUrlAsync("images/logo.png", TimeSpan.FromHours(1), options);

        // Assert
        var query = HttpUtility.ParseQueryString(new Uri(url).Query);
        Assert.Equal("inline", query["response-content-disposition"]);
        Assert.Equal("private", query["response-cache-control"]);
    }

    [Fact]
    public async Task GetPresignedUrlAsync_NullOptions_SameAsGetDownloadUrlAsync()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var url = await provider.GetPresignedUrlAsync("images/logo.png", TimeSpan.FromHours(1));

        // Assert
        Assert.Equal(await provider.GetDownloadUrlAsync("images/logo.png", TimeSpan.FromHours(1)), url);
    }

    [Fact]
    public async Task SaveFileAsync_WithAclAndMetadata_SendsHeadersAsync()
    {
        // Arrange
        var handler = CreatePutHandler([1, 2, 3]);
        var provider = CreateProvider(handler);
        var options = new SaveFileOptions
        {
            Acl = FileAcl.PublicRead,
            CacheControl = "public, max-age=31536000, immutable",
            ContentType = "image/png",
            Metadata = new Dictionary<string, string> { ["owner"] = "catalog" }
        };

        // Act
        await provider.SaveFileAsync("images/logo.png", new MemoryStream([1, 2, 3]), options);

        // Assert — metadata and acl go with the same put, no follow-up request is needed
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("/images/logo.png", request.Uri.AbsolutePath);
        Assert.Equal("public-read", request.Headers["x-oss-object-acl"]);
        Assert.Equal("public, max-age=31536000, immutable", request.Headers["Cache-Control"]);
        Assert.Equal("image/png", request.Headers["Content-Type"]);
        Assert.Equal("catalog", request.Headers["x-oss-meta-owner"]);
    }

    [Fact]
    public async Task SaveFileAsync_DefaultAcl_SendsNoAclHeaderAsync()
    {
        // Arrange
        var handler = CreatePutHandler([1]);
        var provider = CreateProvider(handler);

        // Act
        await provider.SaveFileAsync("images/logo.png", new MemoryStream([1]), new SaveFileOptions { CacheControl = "private" });

        // Assert — Default inherits the bucket acl, sending x-oss-object-acl would make the object follow the object acl instead
        var request = Assert.Single(handler.Requests);
        Assert.False(request.Headers.ContainsKey("x-oss-object-acl"));
        Assert.Equal("private", request.Headers["Cache-Control"]);
    }

    [Fact]
    public async Task SaveFileAsync_WithOptions_ReturnsHashesAsync()
    {
        // Arrange
        var content = new byte[] { 1, 2, 3 };
        var handler = CreatePutHandler(content);
        var provider = CreateProvider(handler);

        // Act
        var hashes = await provider.SaveFileAsync("images/logo.png", new MemoryStream(content), new SaveFileOptions());

        // Assert — the etag and the hashes come with the put response, no follow-up request is made to read the metadata back
        Assert.Single(handler.Requests);
        Assert.Equal(
            new FileHashes("\"B5AC6F1B2C1B4E5D6F7A8B9C0D1E2F30\"", "b5ac6f1b2c1b4e5d6f7a8b9c0d1e2f30", SdkCrc64(content)),
            hashes);
    }

    [Fact]
    public async Task SaveFileAsync_KmsEncrypted_Md5IsNullAsync()
    {
        // Arrange
        var content = new byte[] { 1, 2, 3 };
        var handler = CreatePutHandler(content, serverSideEncryption: "KMS");
        var provider = CreateProvider(handler);

        // Act
        var hashes = await provider.SaveFileAsync("images/logo.png", new MemoryStream(content), new SaveFileOptions());

        // Assert — the etag of a KMS encrypted object is not guaranteed to be the md5, the etag itself and the crc64 are still there
        Assert.Equal(new FileHashes("\"B5AC6F1B2C1B4E5D6F7A8B9C0D1E2F30\"", null, SdkCrc64(content)), hashes);
    }

    [Fact]
    public async Task SaveFileAsync_ResponseWithoutETag_ThrowsInvalidOperationExceptionAsync()
    {
        // Arrange
        var handler = CreatePutHandler([1], etag: null);
        var provider = CreateProvider(handler);

        // Act & Assert — the service always answers a put with an etag, a response without one is not a success
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.SaveFileAsync("images/logo.png", new MemoryStream([1]), new SaveFileOptions()));
    }

    [Fact]
    public async Task GetUploadUrlAsync_WithOptions_ReturnsMetadataAndSignedHeadersAsync()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var provider = CreateProvider(handler);
        var options = new SaveFileOptions
        {
            Acl = FileAcl.PublicRead,
            CacheControl = "public, max-age=31536000, immutable",
            ContentType = "image/png",
            Metadata = new Dictionary<string, string> { ["owner"] = "catalog" }
        };

        // Act
        var result = await provider.GetUploadUrlAsync("images/logo.png", TimeSpan.FromHours(1), options);

        // Assert — presigning is local, the uploader must send both the signed headers (x-oss-*, content-type) and
        // the unsigned metadata headers (cache-control), the sdk only reports the former.
        Assert.Empty(handler.Requests);
        var query = HttpUtility.ParseQueryString(new Uri(result.Url).Query);
        Assert.Equal("/images/logo.png", new Uri(result.Url).AbsolutePath);
        Assert.False(string.IsNullOrEmpty(query["x-oss-signature"]));
        Assert.Equal("public-read", result.Headers["x-oss-object-acl"]);
        Assert.Equal("public, max-age=31536000, immutable", result.Headers["Cache-Control"]);
        Assert.Equal("image/png", result.Headers["Content-Type"]);
        Assert.Equal("catalog", result.Headers["x-oss-meta-owner"]);
    }

    [Theory]
    [InlineData(false, false, null, "http://bucket.oss-cn-hangzhou.aliyuncs.com/images/a.png")]
    [InlineData(true, false, null, "https://bucket.oss-cn-hangzhou.aliyuncs.com/images/a.png")]
    [InlineData(false, true, null, "http://bucket.oss-accelerate.aliyuncs.com/images/a.png")]
    [InlineData(
        false,
        false,
        "https://oss-cn-hangzhou-internal.aliyuncs.com",
        "http://bucket.oss-cn-hangzhou-internal.aliyuncs.com/images/a.png")]
    [InlineData(false, false, "127.0.0.1:9000", "http://bucket.127.0.0.1:9000/images/a.png")]
    public void GetPublicUrl_EndpointVariations_UsesMatchingHost(
        bool useHttps,
        bool useAccelerateEndpoint,
        string? endpoint,
        string expected)
    {
        // Arrange
        var provider = CreateProvider(
            new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            o =>
            {
                o.UseHttps = useHttps;
                o.UseAccelerateEndpoint = useAccelerateEndpoint;
                o.Endpoint = endpoint;
            });

        // Act
        var url = provider.GetPublicUrl("images/a.png");

        // Assert
        Assert.Equal(expected, url);
    }

    [Fact]
    public void GetPublicUrl_KeyWithSpacesAndChinese_EscapesEachSegment()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var url = provider.GetPublicUrl("images/产品 手册.png");

        // Assert — only the segments are escaped, the path separators stay
        Assert.Equal(
            "http://bucket.oss-cn-hangzhou.aliyuncs.com/images/%E4%BA%A7%E5%93%81%20%E6%89%8B%E5%86%8C.png",
            url);
    }

    [Fact]
    public async Task InitiateMultipartUploadAsync_WithOptions_SendsMetadataAsync()
    {
        // Arrange
        var handler = CreateXmlHandler(InitiateMultipartUploadResponse);
        var provider = CreateProvider(handler);
        var options = new SaveFileOptions
        {
            Acl = FileAcl.PublicRead, CacheControl = "public, max-age=31536000, immutable", ContentType = "image/png"
        };

        // Act
        var uploadId = await provider.InitiateMultipartUploadAsync("images/a.png", options);

        // Assert — the initiate request carries no acl, it is applied when the upload completes
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/images/a.png", request.Uri.AbsolutePath);
        Assert.Contains("uploads", request.Uri.Query);
        Assert.Equal("public, max-age=31536000, immutable", request.Headers["Cache-Control"]);
        Assert.Equal("image/png", request.Headers["Content-Type"]);
        Assert.False(request.Headers.ContainsKey("x-oss-object-acl"));
        Assert.Equal("upload-1", uploadId);
    }

    [Fact]
    public async Task GetPartUploadUrlsAsync_TwoPartsFromSecond_UrlsCarryPartNumbersAsync()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var provider = CreateProvider(handler);

        // Act
        var urls = await provider.GetPartUploadUrlsAsync("images/a.png", "upload-1", 2, 2, TimeSpan.FromHours(1));

        // Assert — presigning is local, each url is bound to its part number and the upload
        Assert.Empty(handler.Requests);
        Assert.Equal(new[] { 2, 3 }, urls.Select(x => x.PartNumber));
        var queries = urls.Select(x => HttpUtility.ParseQueryString(new Uri(x.Url).Query)).ToList();
        Assert.Equal(new[] { "2", "3" }, queries.Select(x => x["partNumber"]));
        Assert.All(queries, x => Assert.Equal("upload-1", x["uploadId"]));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public async Task GetPartUploadUrlsAsync_InvalidRange_ThrowsArgumentOutOfRangeExceptionAsync(
        int startPartNumber,
        int partCount)
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => provider.GetPartUploadUrlsAsync("images/a.png", "upload-1", startPartNumber, partCount, TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task CompleteMultipartUploadAsync_WithParts_SendsPartsAndAclAsync()
    {
        // Arrange
        var handler = CreateXmlHandler(CompleteMultipartUploadResponse);
        var provider = CreateProvider(handler);
        var options = new SaveFileOptions { Acl = FileAcl.PublicRead };

        // Act
        await provider.CompleteMultipartUploadAsync(
            "images/a.png",
            "upload-1",
            [new UploadedPart(1, "etag-1"), new UploadedPart(2, "etag-2")],
            options);

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/images/a.png", request.Uri.AbsolutePath);
        Assert.Equal("upload-1", HttpUtility.ParseQueryString(request.Uri.Query)["uploadId"]);
        Assert.Equal("public-read", request.Headers["x-oss-object-acl"]);
        Assert.Contains("<PartNumber>1</PartNumber>", request.Body);
        Assert.Contains("<ETag>etag-1</ETag>", request.Body);
        Assert.Contains("<PartNumber>2</PartNumber>", request.Body);
        Assert.Contains("<ETag>etag-2</ETag>", request.Body);
    }

    [Fact]
    public async Task CompleteMultipartUploadAsync_WithParts_ReturnsEtagAndCrc64Async()
    {
        // Arrange — the etag is in the response body, the crc64 of the whole file is in a response header
        var handler = CreateXmlHandler(CompleteMultipartUploadResponse, "16951443991259521618");
        var provider = CreateProvider(handler);

        // Act
        var hashes = await provider.CompleteMultipartUploadAsync(
            "images/a.png",
            "upload-1",
            [new UploadedPart(1, "etag-1")],
            new SaveFileOptions());

        // Assert — the etag of a multipart upload is built from the part etags and is not an md5, the storage has no md5 of
        // the whole file, so the crc64 is the only hash to verify the content with
        Assert.Single(handler.Requests);
        Assert.Equal(new FileHashes("\"D2B2A1C3\"", null, 16951443991259521618UL), hashes);
    }

    [Fact]
    public async Task CompleteMultipartUploadAsync_ResponseWithoutETag_ThrowsInvalidOperationExceptionAsync()
    {
        // Arrange
        var handler = CreateXmlHandler("<CompleteMultipartUploadResult><Bucket>bucket</Bucket></CompleteMultipartUploadResult>");
        var provider = CreateProvider(handler);

        // Act & Assert — the service reports the etag of the created file, a response without one is not a success
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.CompleteMultipartUploadAsync("images/a.png", "upload-1", [new UploadedPart(1, "etag-1")], new SaveFileOptions()));
    }

    [Fact]
    public async Task AbortMultipartUploadAsync_ExistingUpload_SendsDeleteAsync()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        var provider = CreateProvider(handler);

        // Act
        await provider.AbortMultipartUploadAsync("images/a.png", "upload-1");

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("/images/a.png", request.Uri.AbsolutePath);
        Assert.Equal("upload-1", HttpUtility.ParseQueryString(request.Uri.Query)["uploadId"]);
    }

    [Fact]
    public void AddAliyunOssFileProviders_ResolvesSameStorageProviderForAllFileInterfaces()
    {
        // Arrange
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ossClient:AccessKeyId"] = "access-key-id",
                ["ossClient:AccessKeySecret"] = "access-key-secret",
                ["ossClient:BucketName"] = "bucket"
            }).Build();
        var injector = new ServiceCollection().AddCqrs().AddDefaultDateTimeAndRandomProvider();

        // Act
        injector.AddAliyunOssFileProviders(configuration);
        using var scope = injector.Services.BuildServiceProvider().CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageProvider>();

        // Assert — existing code injects the two old interfaces, they must get the very same instance
        Assert.IsType<AliyunOssStorageProvider>(storage);
        Assert.Same(storage, scope.ServiceProvider.GetRequiredService<IFileProvider>());
        Assert.Same(storage, scope.ServiceProvider.GetRequiredService<IFileDeliveryProvider>());
    }

    [Fact]
    public async Task GetFileStreamAsync_FileMissing_ThrowsFileNotFoundExceptionAsync()
    {
        // Arrange
        var handler = CreateErrorHandler(HttpStatusCode.NotFound, "NoSuchKey");
        var provider = CreateProvider(handler);

        // Act & Assert — the sdk throws OperationException for every non-2xx response, the provider maps 404 to the
        // exception IFileProvider promises, so callers work the same with every IFileProvider implementation.
        await Assert.ThrowsAsync<FileNotFoundException>(() => provider.GetFileStreamAsync("images/missing.png"));
    }

    [Fact]
    public async Task GetFileStreamAsync_AccessDenied_ThrowsOperationExceptionAsync()
    {
        // Arrange
        var handler = CreateErrorHandler(HttpStatusCode.Forbidden, "AccessDenied");
        var provider = CreateProvider(handler);

        // Act & Assert — only 404 is mapped, other failures keep the sdk exception with status code and request id
        await Assert.ThrowsAsync<OperationException>(() => provider.GetFileStreamAsync("images/a.png"));
    }

    [Fact]
    public async Task GetFileMetadataAsync_NormalObject_ReturnsMd5AndCrc64Async()
    {
        // Arrange
        var handler = CreateHeadHandler(
            new Dictionary<string, string>
            {
                ["ETag"] = "\"B5AC6F1B2C1B4E5D6F7A8B9C0D1E2F30\"",
                ["x-oss-object-type"] = "Normal",
                ["x-oss-hash-crc64ecma"] = "14892662637445315124",
                ["Content-Type"] = "image/png",
                ["Cache-Control"] = "private",
                ["Content-Disposition"] = "inline",
                ["Content-Encoding"] = "identity",
                ["Content-Length"] = "12345",
                ["x-oss-meta-Owner"] = "catalog",
                ["Last-Modified"] = "Thu, 31 Dec 2026 14:45:24 GMT"
            });
        var provider = CreateProvider(handler);

        // Act
        var metadata = await provider.GetFileMetadataAsync("images/a.png");

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Head, request.Method);
        Assert.Equal("/images/a.png", request.Uri.AbsolutePath);
        Assert.NotNull(metadata);
        Assert.Equal("\"B5AC6F1B2C1B4E5D6F7A8B9C0D1E2F30\"", metadata.ETag);
        // A file uploaded with a single PutObject has the md5 of the content as its etag, it is exposed in lowercase hex
        // so it compares with the md5 a client computed directly.
        Assert.Equal("b5ac6f1b2c1b4e5d6f7a8b9c0d1e2f30", metadata.Md5);
        Assert.Equal(14892662637445315124UL, metadata.Crc64);
        Assert.Equal(12345, metadata.ContentLength);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 14, 45, 24, TimeSpan.Zero), metadata.LastModified);
        Assert.Equal("image/png", metadata.ContentType);
        Assert.Equal("private", metadata.CacheControl);
        Assert.Equal("inline", metadata.ContentDisposition);
        Assert.Equal("identity", metadata.ContentEncoding);
        Assert.Equal("catalog", metadata.Metadata!["owner"]);
    }

    [Fact]
    public async Task GetFileMetadataAsync_MultipartObject_Md5IsNullAsync()
    {
        // Arrange
        var handler = CreateHeadHandler(
            new Dictionary<string, string>
            {
                ["ETag"] = "\"56E2D1431834E1399DEACC682570F97D-3\"",
                ["x-oss-object-type"] = "Multipart",
                ["x-oss-hash-crc64ecma"] = "16951443991259521618",
                ["Content-Type"] = "application/octet-stream",
                ["Content-Length"] = "254800"
            });
        var provider = CreateProvider(handler);

        // Act
        var metadata = await provider.GetFileMetadataAsync("videos/a.mp4");

        // Assert — the etag of a multipart upload is built from the part etags and is not an md5, the crc64 is of the whole content
        Assert.NotNull(metadata);
        Assert.Equal("\"56E2D1431834E1399DEACC682570F97D-3\"", metadata.ETag);
        Assert.Null(metadata.Md5);
        Assert.Equal(16951443991259521618UL, metadata.Crc64);
        Assert.Equal(254800, metadata.ContentLength);
        Assert.Equal("application/octet-stream", metadata.ContentType);
        Assert.Null(metadata.Metadata);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetFileMetadataAsync_FileMissing_ReturnsNullAsync(bool withErrorCode)
    {
        // Arrange — the service reports NoSuchKey in the x-oss-err header, a bare 404 without it must work as well
        var handler = withErrorCode
            ? CreateHeadErrorHandler()
            : new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var provider = CreateProvider(handler);

        // Act
        var metadata = await provider.GetFileMetadataAsync("images/missing.png");

        // Assert — a missing file is an answer, not a failure, so it can be used to tell whether an upload has landed
        Assert.Null(metadata);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Head, request.Method);
    }

    [Fact]
    public async Task GetFileMetadataAsync_AccessDenied_ThrowsOperationExceptionAsync()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var provider = CreateProvider(handler);

        // Act & Assert
        await Assert.ThrowsAsync<OperationException>(() => provider.GetFileMetadataAsync("images/a.png"));
    }

    [Theory]
    [InlineData("85f38228f035884df97d94501ffe457b")]
    [InlineData("85F38228F035884DF97D94501FFE457B")]
    public async Task GetUploadUrlAsync_WithContentMd5_SignsContentMd5Async(string contentMd5)
    {
        // Arrange
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var provider = CreateProvider(handler);

        // Act
        var result = await provider.GetUploadUrlAsync("images/a.png", TimeSpan.FromHours(1), new SaveFileOptions(), contentMd5);

        // Assert — presigning is local, Content-MD5 takes part in the signature so the uploader must send it back and
        // the storage rejects a content that does not match it
        Assert.Empty(handler.Requests);
        Assert.False(string.IsNullOrEmpty(HttpUtility.ParseQueryString(new Uri(result.Url).Query)["x-oss-signature"]));
        Assert.Equal("hfOCKPA1iE35fZRQH/5Few==", result.Headers["Content-MD5"]);
    }

    [Fact]
    public async Task GetUploadUrlAsync_WithoutContentMd5_NoContentMd5HeaderAsync()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var result = await provider.GetUploadUrlAsync("images/a.png", TimeSpan.FromHours(1), new SaveFileOptions());

        // Assert
        Assert.False(result.Headers.ContainsKey("Content-MD5"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("85f38228f035884df97d94501ffe457")]
    [InlineData("zzf38228f035884df97d94501ffe457b")]
    public async Task GetUploadUrlAsync_InvalidContentMd5_ThrowsFormatExceptionAsync(string contentMd5)
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act & Assert — a malformed md5 would only fail later at the uploader with an obscure InvalidDigest
        await Assert.ThrowsAsync<FormatException>(
            () => provider.GetUploadUrlAsync("images/a.png", TimeSpan.FromHours(1), new SaveFileOptions(), contentMd5));
    }

    [Fact]
    public async Task CopyFileAsync_WithoutOptions_CopiesMetadataAndAclAsync()
    {
        // Arrange
        var handler = CreateXmlHandler(CopyObjectResponse);
        var provider = CreateProvider(handler);

        // Act
        var etag = await provider.CopyFileAsync("images/a b.png", "images/copy.png");

        // Assert — no directive and no acl header, so the storage copies both from the source file
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("/images/copy.png", request.Uri.AbsolutePath);
        Assert.Equal("/bucket/images/a%20b.png", request.Headers["x-oss-copy-source"]);
        Assert.False(request.Headers.ContainsKey("x-oss-metadata-directive"));
        Assert.False(request.Headers.ContainsKey("x-oss-object-acl"));
        Assert.False(request.Headers.ContainsKey("x-oss-copy-source-if-match"));
        Assert.Equal("\"ABC\"", etag);
    }

    [Theory]
    [InlineData(FileAcl.Default, "default")]
    [InlineData(FileAcl.Private, "private")]
    [InlineData(FileAcl.PublicRead, "public-read")]
    public async Task CopyFileAsync_WithOptions_ReplacesMetadataAndAclAsync(FileAcl acl, string expectedAcl)
    {
        // Arrange
        var handler = CreateXmlHandler(CopyObjectResponse);
        var provider = CreateProvider(handler);
        var options = new SaveFileOptions
        {
            Acl = acl,
            ContentType = "image/jpeg",
            CacheControl = "public",
            Metadata = new Dictionary<string, string> { ["owner"] = "catalog" }
        };

        // Act
        await provider.CopyFileAsync("images/a.png", "images/copy.png", options);

        // Assert — Default is sent explicitly, omitting the header would copy the acl of the source file instead
        var request = Assert.Single(handler.Requests);
        Assert.Equal("REPLACE", request.Headers["x-oss-metadata-directive"]);
        Assert.Equal(expectedAcl, request.Headers["x-oss-object-acl"]);
        Assert.Equal("image/jpeg", request.Headers["Content-Type"]);
        Assert.Equal("public", request.Headers["Cache-Control"]);
        Assert.Equal("catalog", request.Headers["x-oss-meta-owner"]);
    }

    [Fact]
    public async Task CopyFileAsync_WithSourceETag_SendsIfMatchAsync()
    {
        // Arrange
        var handler = CreateXmlHandler(CopyObjectResponse);
        var provider = CreateProvider(handler);

        // Act
        await provider.CopyFileAsync("images/a.png", "images/copy.png", null, "\"ABC\"");

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal("\"ABC\"", request.Headers["x-oss-copy-source-if-match"]);
    }

    [Theory]
    [InlineData(HttpStatusCode.PreconditionFailed, "PreconditionFailed")]
    [InlineData(HttpStatusCode.NotFound, "NoSuchKey")]
    public async Task CopyFileAsync_SourceNotAsExpectedWithSourceETag_ReturnsNullAsync(
        HttpStatusCode statusCode,
        string errorCode)
    {
        // Arrange — the source was overwritten (412) or deleted (404) after its etag was read
        var handler = CreateErrorHandler(statusCode, errorCode);
        var provider = CreateProvider(handler);

        // Act
        var etag = await provider.CopyFileAsync("images/a.png", "images/copy.png", null, "\"ABC\"");

        // Assert — the caller asserted the state of the source, it not holding is an answer rather than a failure
        Assert.Null(etag);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("\"ABC\"", request.Headers["x-oss-copy-source-if-match"]);
    }

    [Fact]
    public void ComputeCrc64_KnownCheckValue_MatchesCrc64Xz()
    {
        // Arrange — 0x995DC9BBDF1939FA is the catalogue check value of CRC-64/XZ, the variant OSS reports
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var crc64 = provider.ComputeCrc64(new MemoryStream(Encoding.ASCII.GetBytes("123456789")));

        // Assert
        Assert.Equal(0x995DC9BBDF1939FAUL, crc64);
    }

    [Fact]
    public void ComputeCrc64_EmptyContent_IsZero()
    {
        // Arrange
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var crc64 = provider.ComputeCrc64(new MemoryStream([]));

        // Assert
        Assert.Equal(0UL, crc64);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(80 * 1024 + 1)]
    public void ComputeCrc64_ArbitraryContent_SameAsSdk(int size)
    {
        // Arrange — the sdk's implementation is the reference, it is what the storage answers with
        var content = RandomNumberGenerator.GetBytes(size);
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act & Assert
        Assert.Equal(SdkCrc64(content), provider.ComputeCrc64(new MemoryStream(content)));
    }

    [Fact]
    public void ComputeCrc64_SeekedStream_ReadsFromCurrentPositionAndLeavesItOpen()
    {
        // Arrange
        var content = RandomNumberGenerator.GetBytes(1_000);
        var stream = new MemoryStream(content);
        stream.Position = 400;
        var provider = CreateProvider(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        // Act
        var crc64 = provider.ComputeCrc64(stream);

        // Assert
        Assert.Equal(SdkCrc64(content[400..]), crc64);
        Assert.True(stream.CanRead);
        Assert.Equal(content.Length, stream.Position);
    }

    [Fact]
    public async Task CopyFileAsync_SourceMissing_ThrowsFileNotFoundExceptionAsync()
    {
        // Arrange
        var handler = CreateErrorHandler(HttpStatusCode.NotFound, "NoSuchKey");
        var provider = CreateProvider(handler);

        // Act & Assert — without the etag assertion a missing source is simply an error
        await Assert.ThrowsAsync<FileNotFoundException>(() => provider.CopyFileAsync("images/missing.png", "images/copy.png"));
    }

    [Fact]
    public async Task CopyFileAsync_AccessDenied_ThrowsOperationExceptionAsync()
    {
        // Arrange
        var handler = CreateErrorHandler(HttpStatusCode.Forbidden, "AccessDenied");
        var provider = CreateProvider(handler);

        // Act & Assert
        await Assert.ThrowsAsync<OperationException>(
            () => provider.CopyFileAsync("images/a.png", "images/copy.png", null, "\"ABC\""));
    }

    private const string CopyObjectResponse = """
        <?xml version="1.0" encoding="UTF-8"?>
        <CopyObjectResult>
            <ETag>"ABC"</ETag>
        </CopyObjectResult>
        """;

    private static FakeHttpMessageHandler CreateXmlHandler(string xml, string? hashCrc64 = null)
    {
        return new FakeHttpMessageHandler(
            _ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(xml, Encoding.UTF8, "application/xml")
                };
                if (hashCrc64 != null)
                {
                    response.Headers.TryAddWithoutValidation("x-oss-hash-crc64ecma", hashCrc64);
                }

                return response;
            });
    }

    // The headers the service answers a successful PutObject with. The crc64 has to be the one of the uploaded content,
    // the sdk verifies it and rejects the response otherwise.
    private static FakeHttpMessageHandler CreatePutHandler(
        byte[] content,
        string? etag = "\"B5AC6F1B2C1B4E5D6F7A8B9C0D1E2F30\"",
        string? serverSideEncryption = null)
    {
        var headers = new Dictionary<string, string> { ["x-oss-hash-crc64ecma"] = SdkCrc64(content).ToString() };
        if (etag != null)
        {
            headers["ETag"] = etag;
        }

        if (serverSideEncryption != null)
        {
            headers["x-oss-server-side-encryption"] = serverSideEncryption;
        }

        return new FakeHttpMessageHandler(_ => CreateResponseWithHeaders(HttpStatusCode.OK, headers));
    }

    // The headers of a HEAD response are spread over HttpResponseMessage in .NET: Last-Modified and Content-* belong to
    // the content, the others to the response itself, while the sdk reads them from both.
    private static FakeHttpMessageHandler CreateHeadHandler(Dictionary<string, string> headers)
    {
        return new FakeHttpMessageHandler(_ => CreateResponseWithHeaders(HttpStatusCode.OK, headers));
    }

    // The service reports the error of a HEAD request in the x-oss-err header, as HEAD responses carry no body.
    private static FakeHttpMessageHandler CreateHeadErrorHandler()
    {
        return new FakeHttpMessageHandler(
            _ => CreateResponseWithHeaders(
                HttpStatusCode.NotFound,
                new Dictionary<string, string> { ["x-oss-err"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(ErrorXml("NoSuchKey"))) }));
    }

    private static FakeHttpMessageHandler CreateErrorHandler(HttpStatusCode statusCode, string errorCode)
    {
        return new FakeHttpMessageHandler(
            _ => new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(ErrorXml(errorCode), Encoding.UTF8, "application/xml")
            });
    }

    private static HttpResponseMessage CreateResponseWithHeaders(HttpStatusCode statusCode, Dictionary<string, string> headers)
    {
        // A HEAD response has no body, the empty content only carries the content headers.
        var response = new HttpResponseMessage(statusCode) { Content = new ByteArrayContent([]) };
        foreach (var (name, value) in headers)
        {
            var added = response.Headers.TryAddWithoutValidation(name, value)
                        || response.Content.Headers.TryAddWithoutValidation(name, value);
            Assert.True(added, $"{name} is not a valid response or content header.");
        }

        return response;
    }

    private static string ErrorXml(string errorCode)
    {
        return $"<Error><Code>{errorCode}</Code><Message>error</Message></Error>";
    }

    private static ulong SdkCrc64(byte[] content)
    {
        var hash = new HashCrc64(BitConverter.GetBytes(0ul));
        hash.Update(content, 0, content.Length);
        return BitConverter.ToUInt64(hash.Final(), 0);
    }

    private static AliyunOssStorageProvider CreateProvider(
        FakeHttpMessageHandler handler,
        Action<AliyunOssOptions>? configureOptions = null)
    {
        var configuration = Configuration.LoadDefault();
        configuration.Region = "cn-hangzhou";
        configuration.CredentialsProvider = new StaticCredentialsProvider("access-key-id", "access-key-secret");
        configuration.HttpTransport = new HttpTransport(handler);
        // The same instant as the real clock, only expressed with a +08:00 offset.
        var dateTimeProvider = Substitute.For<IDateTimeProvider>();
        dateTimeProvider.Now().Returns(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)));
        var options = new AliyunOssOptions
        {
            AccessKeyId = "access-key-id",
            AccessKeySecret = "access-key-secret",
            BucketName = "bucket",
            Region = "cn-hangzhou"
        };
        configureOptions?.Invoke(options);
        return new AliyunOssStorageProvider(new Client(configuration), dateTimeProvider, Options.Create(options));
    }
}
