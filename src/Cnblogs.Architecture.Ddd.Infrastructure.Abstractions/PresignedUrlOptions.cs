namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     The response headers to override when the file is accessed through a presigned url,
///     the headers stored with the file are used for the ones left null.
/// </summary>
public record PresignedUrlOptions
{
    /// <summary>
    ///     The content-type returned to the user.
    /// </summary>
    public string? ContentType { get; init; }

    /// <summary>
    ///     The cache-control returned to the user, e.g. <c>private</c>.
    /// </summary>
    public string? CacheControl { get; init; }

    /// <summary>
    ///     The content-disposition returned to the user, e.g. <c>inline</c> to preview the file in browser.
    /// </summary>
    public string? ContentDisposition { get; init; }

    /// <summary>
    ///     The content-encoding returned to the user.
    /// </summary>
    public string? ContentEncoding { get; init; }

    /// <summary>
    ///     The content-language returned to the user.
    /// </summary>
    public string? ContentLanguage { get; init; }
}
