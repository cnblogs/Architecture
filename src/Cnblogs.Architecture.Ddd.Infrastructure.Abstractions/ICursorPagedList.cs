using System.Collections;

namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
/// Marker interface for <see cref="CursorPagedList{T}"/>
/// </summary>
public interface ICursorPagedList
{
    /// <summary>
    /// Get items of current page
    /// </summary>
    /// <returns></returns>
    IEnumerable GetItems();
}
