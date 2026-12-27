using System.Net;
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

public class AliyunOssFileDeliveryProviderTests
{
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
    public void AddAliyunOssFileProviders_AccessKeyConfigured_ResolvesFileDeliveryProvider()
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
        var provider = injector.Services.BuildServiceProvider().GetRequiredService<IFileDeliveryProvider>();

        // Assert
        Assert.IsType<AliyunOssFileDeliveryProvider>(provider);
    }

    private static AliyunOssFileDeliveryProvider CreateProvider(FakeHttpMessageHandler handler)
    {
        var configuration = Configuration.LoadDefault();
        configuration.Region = "cn-hangzhou";
        configuration.CredentialsProvider = new StaticCredentialsProvider("access-key-id", "access-key-secret");
        configuration.HttpTransport = new HttpTransport(handler);
        // The same instant as the real clock, only expressed with a +08:00 offset.
        var dateTimeProvider = Substitute.For<IDateTimeProvider>();
        dateTimeProvider.Now().Returns(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)));
        return new AliyunOssFileDeliveryProvider(
            new Client(configuration),
            dateTimeProvider,
            Options.Create(
                new AliyunOssOptions
                {
                    AccessKeyId = "access-key-id",
                    AccessKeySecret = "access-key-secret",
                    BucketName = "bucket",
                    Region = "cn-hangzhou"
                }));
    }
}
