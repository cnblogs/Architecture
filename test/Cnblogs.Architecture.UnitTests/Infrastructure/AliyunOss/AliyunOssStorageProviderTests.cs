using System.Net;
using System.Text;
using System.Web;
using AlibabaCloud.OSS.V2;
using AlibabaCloud.OSS.V2.Credentials;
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
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var provider = CreateProvider(handler);

        // Act
        await provider.SaveFileAsync("images/logo.png", new MemoryStream([1]), new SaveFileOptions { CacheControl = "private" });

        // Assert — Default inherits the bucket acl, sending x-oss-object-acl would make the object follow the object acl instead
        var request = Assert.Single(handler.Requests);
        Assert.False(request.Headers.ContainsKey("x-oss-object-acl"));
        Assert.Equal("private", request.Headers["Cache-Control"]);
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

    private static FakeHttpMessageHandler CreateXmlHandler(string xml)
    {
        return new FakeHttpMessageHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(xml, Encoding.UTF8, "application/xml")
            });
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
