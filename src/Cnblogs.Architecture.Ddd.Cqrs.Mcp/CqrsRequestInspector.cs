using Cnblogs.Architecture.Ddd.Cqrs.Abstractions;
using Cnblogs.Architecture.Ddd.Cqrs.AspNetCore;

namespace Cnblogs.Architecture.Ddd.Cqrs.Mcp;

/// <summary>
///     Detects whether a type is a CQRS Command, Query or web layer orchestration (and whether it is pageable) by
///     inspecting its closed generic interfaces.
/// </summary>
internal static class CqrsRequestInspector
{
    private static readonly Type[] ReadonlyInterfaces =
    [
        typeof(IQuery<>),
        typeof(IListQuery<>),
        typeof(IOrderedQuery<>),
        typeof(IPageableQuery<>),
        typeof(IModelQuery<>),
        typeof(IPageableModelQuery<>),
        typeof(ICursorPagedQuery<>),
        typeof(ICursorPagedModelQuery<>),
        typeof(IComposition<>)
    ];

    /// <summary>
    ///     Whether <paramref name="type" /> only reads data: an <c>IQuery&lt;T&gt;</c>-family query or an
    ///     <c>IComposition&lt;T&gt;</c>. Such tools are annotated as read-only.
    /// </summary>
    public static bool IsReadonly(Type type)
    {
        var definitions = type.GetInterfaces()
            .Where(i => i.IsGenericType)
            .Select(i => i.GetGenericTypeDefinition())
            .ToHashSet();
        return ReadonlyInterfaces.Any(definitions.Contains);
    }

    /// <summary>
    ///     Whether <paramref name="type" /> is an <c>IPageableQuery&lt;TElement&gt;</c> or <c>IPageableModelQuery&lt;TModel&gt;</c>.
    /// </summary>
    public static bool IsPageable(Type type)
    {
        return type.GetInterfaces().Any(i => i.IsGenericType
            && (i.GetGenericTypeDefinition() == typeof(IPageableQuery<>)
                || i.GetGenericTypeDefinition() == typeof(IPageableModelQuery<>)));
    }

    /// <summary>
    ///     Whether <paramref name="type" /> is an <c>ICursorPagedQuery&lt;TElement&gt;</c> (or its model variant) or an
    ///     <c>ICursorPagedComposition&lt;TElement&gt;</c>.
    /// </summary>
    public static bool IsCursorPaged(Type type)
    {
        return type.GetInterfaces()
            .Any(i => i.IsGenericType
                      && (i.GetGenericTypeDefinition() == typeof(ICursorPagedQuery<>)
                          || i.GetGenericTypeDefinition() == typeof(ICursorPagedComposition<>)));
    }
}
