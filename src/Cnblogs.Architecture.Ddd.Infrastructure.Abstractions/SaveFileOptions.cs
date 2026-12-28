namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     The metadata and access control list to save a file with.
/// </summary>
public record SaveFileOptions
{
    /// <summary>
    ///     The access control list of the file. <see cref="FileAcl.Default" /> does not send an acl,
    ///     so the file inherits the acl of the container (bucket) it is stored in.
    /// </summary>
    public FileAcl Acl { get; init; } = FileAcl.Default;

    /// <summary>
    ///     The content-type of the file, e.g. <c>image/png</c>. Leave it null to let the storage detect it from the filename.
    /// </summary>
    public string? ContentType { get; init; }

    /// <summary>
    ///     The cache-control of the file, e.g. <c>public, max-age=31536000, immutable</c>.
    /// </summary>
    public string? CacheControl { get; init; }

    /// <summary>
    ///     The content-disposition of the file, e.g. <c>inline</c> or <c>attachment; filename=report.pdf</c>.
    /// </summary>
    public string? ContentDisposition { get; init; }

    /// <summary>
    ///     The content-encoding of the file.
    /// </summary>
    public string? ContentEncoding { get; init; }

    /// <summary>
    ///     The user metadata of the file, it is stored with the file but not returned as a response header.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }
}
