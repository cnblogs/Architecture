namespace Cnblogs.Architecture.IntegrationTestProject.Infrastructure;

public class RequestTenantProvider : ITenantProvider
{
    /// <inheritdoc />
    public string Tenant => "tenant-from-di";
}
