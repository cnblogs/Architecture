using Cnblogs.Architecture.Ddd.Domain.Abstractions;

namespace Cnblogs.Architecture.UnitTests.Cqrs.BackgroundWorker;

/// <summary>
///     Error codes of the background worker test commands.
/// </summary>
public class BackgroundTestError(int id, string name) : Enumeration(id, name)
{
    public static readonly BackgroundTestError Default = new(1, "DefaultError");
}
