using Cnblogs.Architecture.Ddd.Cqrs.Mcp;

using Microsoft.Extensions.DependencyInjection;

namespace Cnblogs.Architecture.UnitTests.Cqrs.Mcp;

/// <summary>Open generic service used to check generic registration matching.</summary>
/// <typeparam name="T">The element type.</typeparam>
#pragma warning disable SA1649
public interface IMcpRepository<T>;
#pragma warning restore SA1649

public class CqrsMcpToolCollectionTests
{
    [Fact]
    public void IsService_TypeRegisteredWithoutKey_ReturnsTrue()
    {
        // Arrange
        var services = new ServiceCollection().AddScoped<McpTenantContext>();
        var collection = new CqrsMcpToolCollection(services);

        // Act
        var isService = collection.IsService(typeof(McpTenantContext));

        // Assert
        Assert.True(isService);
    }

    [Fact]
    public void IsService_ClosedGenericOfRegisteredDefinition_ReturnsTrue()
    {
        // Arrange
        var services = new ServiceCollection().AddScoped(typeof(IMcpRepository<>), typeof(McpRepository<>));
        var collection = new CqrsMcpToolCollection(services);

        // Act
        var isService = collection.IsService(typeof(IMcpRepository<string>));

        // Assert
        Assert.True(isService);
    }

    [Fact]
    public void IsService_OnlyRegisteredWithKey_ReturnsFalse()
    {
        // Arrange
        var services = new ServiceCollection().AddKeyedScoped<McpTenantContext>("tenant");
        var collection = new CqrsMcpToolCollection(services);

        // Act
        var isService = collection.IsService(typeof(McpTenantContext));

        // Assert
        Assert.False(isService);
    }

    [Fact]
    public void IsService_ServiceRegisteredAfterCollectionCreated_ReturnsTrue()
    {
        // Arrange — the collection is captured by AddMcp() before the app registers the rest of its services.
        var services = new ServiceCollection();
        var collection = new CqrsMcpToolCollection(services);
        services.AddSingleton<McpTenantContext>();

        // Act
        var isService = collection.IsService(typeof(McpTenantContext));

        // Assert
        Assert.True(isService);
    }

    [Theory]
    [InlineData(typeof(IServiceProvider), true)]
    [InlineData(typeof(IServiceScopeFactory), true)]
    [InlineData(typeof(McpTenantContext), false)]
    public void IsService_WithoutServiceCollection_KnowsOnlyEngineServices(Type type, bool expected)
    {
        // Arrange
        var collection = new CqrsMcpToolCollection();

        // Act
        var isService = collection.IsService(type);

        // Assert
        Assert.Equal(expected, isService);
    }

    private sealed class McpRepository<T> : IMcpRepository<T>;
}
