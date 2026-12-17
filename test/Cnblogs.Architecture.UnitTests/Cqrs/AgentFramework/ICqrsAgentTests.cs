using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AgentFramework;

namespace Cnblogs.Architecture.UnitTests.Cqrs.AgentFramework;

public class ICqrsAgentTests
{
    [Fact]
    public void Interface_ImplementsOrchestration_ExpectTrue()
    {
        // An agent orchestrates Commands and Queries by calling tools, so it is marked as an orchestration.
        Assert.True(typeof(IOrchestration).IsAssignableFrom(typeof(ICqrsAgent)));
    }
}
