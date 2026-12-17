using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

/// <summary>
///     Echoes the caller information an MCP tool injected into the request.
/// </summary>
public record GetCallerQuery(string UserId, string Tenant) : IQuery<string>;
