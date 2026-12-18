using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Cqrs.FakeObjects;

public record TestCursorPagedQuery(int? Limit = null, string? Cursor = null) : ICursorPagedQuery<FakePostDto>;
