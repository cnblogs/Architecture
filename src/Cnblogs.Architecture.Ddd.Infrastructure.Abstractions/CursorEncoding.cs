namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     游标的编码方式。
/// </summary>
public enum CursorEncoding
{
    /// <summary>
    ///     明文，游标就是单个游标键的值，仅支持一个游标键。
    /// </summary>
    Plain,

    /// <summary>
    ///     Base64Url 编码的 JSON，支持多个游标键，内容对外不可见。
    /// </summary>
    Base64
}
