using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.IntegrationTestProject.Application.Queries;

/// <summary>
///     The ids of the background jobs that executed so far.
/// </summary>
public record GetBackgroundJobExecutionsQuery : IListQuery<List<int>>;
