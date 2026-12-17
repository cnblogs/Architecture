namespace Cnblogs.Architecture.IntegrationTestProject.Infrastructure;

/// <summary>
///     DI-registered service injected into MCP tool factories.
/// </summary>
public interface ITenantProvider
{
    /// <summary>
    ///     The tenant of the current request.
    /// </summary>
    string Tenant { get; }
}
