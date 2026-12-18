using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

// ReSharper disable once CheckNamespace
namespace System.Linq;

/// <summary>
///     <see cref="PagingParams" /> 用于 <see cref="IQueryable{T}" /> 的扩展方法。
/// </summary>
public static class QueryPager
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo> CursorValueProperties = new();

    /// <summary>
    ///     使用 <see cref="PagingParams" /> 进行分页。
    /// </summary>
    /// <param name="queryable">要分页的列表。</param>
    /// <param name="pagingParams">分页参数。</param>
    /// <typeparam name="T">被分页的元素类型。</typeparam>
    /// <returns>分页后的列表。</returns>
    public static IQueryable<T> Paging<T>(this IQueryable<T> queryable, PagingParams pagingParams)
    {
        var (pageIndex, pageSize) = pagingParams;
        return queryable.Paging(pageIndex < 0 ? -pageIndex : pageIndex, pageSize < 0 ? -pageSize : pageSize);
    }

    /// <summary>
    ///     对查询进行分页。
    /// </summary>
    /// <param name="queryable">被分页的查询。</param>
    /// <param name="pageIndex">要查询的页码。</param>
    /// <param name="pageSize">要查询的元素数。</param>
    /// <typeparam name="T">被查询的元素类型。</typeparam>
    /// <returns>分页后的查询。</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex" /> 小于等于 0。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize" /> 小于等于 0。</exception>
    public static IQueryable<T> Paging<T>(this IQueryable<T> queryable, int pageIndex, int pageSize)
    {
        if (pageIndex <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageIndex),
                pageIndex,
                nameof(pageIndex) + "must be positive");
        }

        if (pageSize <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageSize),
                pageSize,
                nameof(pageSize) + "must be positive");
        }

        return pageIndex == 1
            ? queryable.Take(pageSize)
            : queryable.Skip((pageIndex - 1) * pageSize).Take(pageSize);
    }

    /// <summary>
    ///     使用游标键和游标值进行键集分页，返回严格位于游标之后的元素。
    ///     <paramref name="queryable" /> 应已按 <paramref name="cursorKeys" /> 排序，且最后一个游标键可以唯一确定一个元素。
    /// </summary>
    /// <param name="queryable">要分页的列表。</param>
    /// <param name="cursorKeys">游标键。</param>
    /// <param name="cursorValues">与 <paramref name="cursorKeys" /> 一一对应的游标值。</param>
    /// <typeparam name="T">被分页的元素类型。</typeparam>
    /// <returns>位于游标之后的元素。</returns>
    /// <exception cref="ArgumentException"><paramref name="cursorKeys" /> 为空，<paramref name="cursorValues" /> 的数量与 <paramref name="cursorKeys" /> 不一致，或值为 <c>null</c>、类型与游标键不匹配。</exception>
    /// <exception cref="InvalidOperationException">游标键的类型既没有比较运算符，也没有 <c>CompareTo</c> 方法。</exception>
    public static IQueryable<T> AfterCursor<T>(
        this IQueryable<T> queryable,
        IReadOnlyList<OrderBySegment> cursorKeys,
        IReadOnlyList<object?> cursorValues)
    {
        return SeekCursor(queryable, cursorKeys, cursorValues, false);
    }

    /// <summary>
    ///     使用游标键和游标值进行键集分页，返回严格位于游标之前的元素。
    ///     <paramref name="queryable" /> 应已按 <paramref name="cursorKeys" /> 的相反方向排序，且最后一个游标键可以唯一确定一个元素。
    /// </summary>
    /// <param name="queryable">要分页的列表。</param>
    /// <param name="cursorKeys">游标键。</param>
    /// <param name="cursorValues">与 <paramref name="cursorKeys" /> 一一对应的游标值。</param>
    /// <typeparam name="T">被分页的元素类型。</typeparam>
    /// <returns>位于游标之前的元素。</returns>
    /// <exception cref="ArgumentException"><paramref name="cursorKeys" /> 为空，<paramref name="cursorValues" /> 的数量与 <paramref name="cursorKeys" /> 不一致，或值为 <c>null</c>、类型与游标键不匹配。</exception>
    /// <exception cref="InvalidOperationException">游标键的类型既没有比较运算符，也没有 <c>CompareTo</c> 方法。</exception>
    public static IQueryable<T> BeforeCursor<T>(
        this IQueryable<T> queryable,
        IReadOnlyList<OrderBySegment> cursorKeys,
        IReadOnlyList<object?> cursorValues)
    {
        return SeekCursor(queryable, cursorKeys, cursorValues, true);
    }

    private static IQueryable<T> SeekCursor<T>(
        IQueryable<T> queryable,
        IReadOnlyList<OrderBySegment> cursorKeys,
        IReadOnlyList<object?> cursorValues,
        bool before)
    {
        ArgumentNullException.ThrowIfNull(cursorKeys);
        ArgumentNullException.ThrowIfNull(cursorValues);
        if (cursorKeys.Count == 0)
        {
            throw new ArgumentException("Cursor keys cannot be empty.", nameof(cursorKeys));
        }

        if (cursorValues.Count != cursorKeys.Count)
        {
            throw new ArgumentException(
                $"Cursor values count ({cursorValues.Count}) does not match cursor keys count ({cursorKeys.Count}).",
                nameof(cursorValues));
        }

        // 各个游标键的表达式有各自的参数，替换为同一个参数后才能拼进一个谓词。
        var parameter = Expression.Parameter(typeof(T), "x");
        Expression? predicate = null;
        Expression? equals = null;
        for (var i = 0; i < cursorKeys.Count; i++)
        {
            var (isDesc, keyExpression) = cursorKeys[i];
            var key = ParameterReplacer.Replace(keyExpression.Body, keyExpression.Parameters[0], parameter);
            var value = CreateValueExpression(key.Type, cursorValues[i]);
            var currentEquals = CreateEqual(key, value);
            var comparison = CreateComparison(isDesc, key, value, before);
            var term = equals == null ? comparison : Expression.AndAlso(equals, comparison);
            predicate = predicate == null ? term : Expression.OrElse(predicate, term);
            equals = equals == null ? currentEquals : Expression.AndAlso(equals, currentEquals);
        }

        return queryable.Where(Expression.Lambda<Func<T, bool>>(predicate!, parameter));
    }

    private static BinaryExpression CreateEqual(Expression key, Expression value)
    {
        try
        {
            return Expression.MakeBinary(ExpressionType.Equal, key, value);
        }
        catch (InvalidOperationException e)
        {
            throw new InvalidOperationException($"Cursor key '{key}' of type '{key.Type}' does not support equality.", e);
        }
    }

    private static BinaryExpression CreateComparison(bool isDesc, Expression key, Expression value, bool before)
    {
        // 升序时游标之后的元素更大、之前的元素更小，降序时相反。
        var binaryType = isDesc != before ? ExpressionType.LessThan : ExpressionType.GreaterThan;
        try
        {
            return Expression.MakeBinary(binaryType, key, value);
        }
        catch (InvalidOperationException)
        {
            // string 等类型没有 <、> 运算符，改用 CompareTo 的结果和 0 比较。
            var compareToMethod = FindMethod(key.Type, nameof(IComparable.CompareTo), value.Type);
            if (compareToMethod == null)
            {
                throw new InvalidOperationException($"Cursor key '{key}' of type '{key.Type}' does not support comparison.");
            }

            return Expression.MakeBinary(binaryType, Expression.Call(key, compareToMethod, value), Expression.Constant(0));
        }
    }

    private static MethodInfo? FindMethod(Type type, string name, Type parameterType)
    {
        return type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(method => method.Name == name
                                      && method.GetParameters() is [{ ParameterType: var parameter }]
                                      && parameter.IsAssignableFrom(parameterType));
    }

    private static Expression CreateValueExpression(Type keyType, object? value)
    {
        if (value == null)
        {
            throw new ArgumentException("Cursor values cannot be null.", nameof(value));
        }

        var valueType = value.GetType();
        if (valueType != keyType && valueType != Nullable.GetUnderlyingType(keyType))
        {
            throw new ArgumentException($"Cursor value type '{valueType}' does not match cursor key type '{keyType}'.", nameof(value));
        }

        // 模仿闭包字段访问的形状，让 EF Core 等提供程序把值提取为参数，而不是内联成常量导致查询缓存失效。
        var holderType = typeof(CursorValueHolder<>).MakeGenericType(valueType);
        var valueProperty = CursorValueProperties.GetOrAdd(
            holderType,
            static type => type.GetProperty(nameof(CursorValueHolder<object>.Value))!);
        var holder = Activator.CreateInstance(holderType);
        valueProperty.SetValue(holder, value);
        var valueExpression = Expression.Property(Expression.Constant(holder), valueProperty);

        // 可空的游标键对应非空的值，提升为可空类型后才能比较。
        return valueExpression.Type == keyType ? valueExpression : Expression.Convert(valueExpression, keyType);
    }

    private sealed class CursorValueHolder<T>
    {
        public T? Value { get; set; }
    }

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        public static Expression Replace(Expression body, ParameterExpression from, ParameterExpression to)
        {
            return new ParameterReplacer(from, to).Visit(body);
        }

        /// <inheritdoc />
        protected override Expression VisitParameter(ParameterExpression node)
        {
            return node == from ? to : node;
        }
    }
}
