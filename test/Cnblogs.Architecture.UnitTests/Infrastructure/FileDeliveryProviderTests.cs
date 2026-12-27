using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Infrastructure;

public class FileDeliveryProviderTests
{
    // ReSharper disable once UnusedType.Global
    private class TwoArgsOnlyDeliveryProvider : IFileDeliveryProvider
    {
        public Task<string> GetDownloadUrlAsync(string filename, TimeSpan duration)
        {
            return Task.FromResult($"https://files.example.com/{filename}?duration={duration.TotalSeconds}");
        }
    }

    [Fact]
    public async Task GetDownloadUrlAsync_DefaultImplementation_FallsBackToTwoArgsAsync()
    {
        // Arrange
        IFileDeliveryProvider provider = new TwoArgsOnlyDeliveryProvider();

        // Act
        var url = await provider.GetDownloadUrlAsync("a.txt", TimeSpan.FromMinutes(5), "b.txt");

        // Assert — the download file name is ignored, the url still works
        Assert.Equal("https://files.example.com/a.txt?duration=300", url);
    }

    [Fact]
    public async Task SetFileAclAsync_DefaultImplementation_ThrowsNotSupportedExceptionAsync()
    {
        // Arrange
        IFileDeliveryProvider provider = new TwoArgsOnlyDeliveryProvider();

        // Act & Assert
        await Assert.ThrowsAsync<NotSupportedException>(() => provider.SetFileAclAsync("a.txt", FileAcl.PublicRead));
    }
}
