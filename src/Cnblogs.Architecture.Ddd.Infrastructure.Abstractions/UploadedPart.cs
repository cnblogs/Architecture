namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     A part that has been uploaded in a multipart upload.
/// </summary>
/// <param name="PartNumber">The number of the part, starts from 1.</param>
/// <param name="ETag">The etag returned by the storage when the part was uploaded.</param>
public record UploadedPart(int PartNumber, string ETag);
