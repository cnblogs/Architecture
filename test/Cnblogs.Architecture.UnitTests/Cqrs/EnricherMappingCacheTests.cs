using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Cqrs;

public class EnricherMappingCacheTests
{
    [Fact]
    public void GetContainerInfo_CursorPagedList_ExtractsItems()
    {
        // Arrange
        var cache = new EnricherMappingCache();
        CursorPagedList<string> list = new(["a", "b"], "abc", null, 10);

        // Act
        var containerInfo = cache.GetContainerInfo(typeof(CursorPagedList<string>));

        // Assert
        Assert.True(containerInfo.IsEnumerable);
        Assert.Equal(typeof(string), containerInfo.ElementType);
        Assert.Equal(["a", "b"], containerInfo.ExtractItems!(list).Cast<string>());
    }
}
