namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     The etag and the hashes of a stored file, returned when the storage writes the file, so the file can be indexed
///     without reading its metadata back.
/// </summary>
/// <param name="ETag">The etag of the file, see <see cref="FileMetadata.ETag" />.</param>
/// <param name="Md5">
///     The MD5 of the content in lowercase hex, null when the storage has no MD5 for the file, see
///     <see cref="FileMetadata.Md5" />.
/// </param>
/// <param name="Crc64">The CRC64-ECMA of the content, null when the storage has no CRC64 for the file, see <see cref="FileMetadata.Crc64" />.</param>
public record FileHashes(string ETag, string? Md5, ulong? Crc64);
