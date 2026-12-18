using System.Diagnostics;
using System.Text;
using Cnblogs.Architecture.IntegrationTests;
using Microsoft.Extensions.Hosting;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework($"Cnblogs.Architecture.IntegrationTests.{nameof(IntegrationTestFramework)}", "Cnblogs.Architecture.IntegrationTests")]

namespace Cnblogs.Architecture.IntegrationTests;

public class IntegrationTestFramework : XunitTestFramework
{
    public IntegrationTestFramework(IMessageSink messageSink)
        : base(messageSink)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Trace.Listeners.Add(new ConsoleTraceListener());

        // WebApplicationFactory runs the application under test as Development unless told otherwise: unhandled exceptions
        // become error pages and development-only validations kick in. Run it like in production instead, whatever the
        // environment of the test process says.
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", Environments.Production);
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", Environments.Production);
    }
}
