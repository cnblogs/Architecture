namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     The metadata of a file stored in an object storage, read back with
///     <see cref="IObjectStorageProvider.GetFileMetadataAsync" /> without downloading the content.
/// </summary>
public record FileMetadata
{
    /// <summary>
    ///     The etag of the file. It identifies the content and changes whenever the content is overwritten. It can be
    ///     passed as <c>sourceETag</c> to <see cref="IObjectStorageProvider.CopyFileAsync" /> to make sure the source
    ///     file has not been overwritten before it is copied.
    /// </summary>
    public required string ETag { get; init; }

    /// <summary>
    ///     The MD5 of the content in lowercase hex. It is null when the storage has no MD5 for the file, e.g. the file
    ///     was uploaded in parts.
    /// </summary>
    public string? Md5 { get; init; }

    /// <summary>
    ///     The CRC64-ECMA of the content. Unlike <see cref="Md5" /> it is also available for files uploaded in parts, but
    ///     it is a weaker hash. A content at hand can be hashed with <see cref="IObjectStorageProvider.ComputeCrc64" />
    ///     to be compared with it.
    /// </summary>
    public ulong? Crc64 { get; init; }

    /// <summary>
    ///     The size of the content in bytes.
    /// </summary>
    public required long ContentLength { get; init; }

    /// <summary>
    ///     The time the file was last written.
    /// </summary>
    public DateTimeOffset? LastModified { get; init; }

    /// <summary>
    ///     The content-type of the file.
    /// </summary>
    public string? ContentType { get; init; }

    /// <summary>
    ///     The cache-control of the file.
    /// </summary>
    public string? CacheControl { get; init; }

    /// <summary>
    ///     The content-disposition of the file.
    /// </summary>
    public string? ContentDisposition { get; init; }

    /// <summary>
    ///     The content-encoding of the file.
    /// </summary>
    public string? ContentEncoding { get; init; }

    /// <summary>
    ///     The user metadata of the file, the keys are in lowercase.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }
}
