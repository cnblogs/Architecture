using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cnblogs.Architecture.IntegrationTests;

public class TestEnvironmentTests
{
    [Fact]
    public void Application_Default_RunsInProduction()
    {
        // Arrange — IntegrationTestFramework pins the environment of the application under test for the whole test suite.
        using var factory = new WebApplicationFactory<Program>();

        // Act
        var environment = factory.Services.GetRequiredService<IHostEnvironment>();

        // Assert
        Assert.Equal(Environments.Production, environment.EnvironmentName);
    }
}
