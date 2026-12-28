namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     The presigned url to upload one part of a multipart upload.
/// </summary>
/// <param name="PartNumber">The number of the part, starts from 1.</param>
/// <param name="Url">
///     The url to send the part content to with a PUT request, the etag of the response is needed to complete the upload.
/// </param>
public record PresignedPartUrl(int PartNumber, string Url);
