namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     The presigned url to upload a file directly.
/// </summary>
/// <param name="Url">The url to send the file content to with a PUT request.</param>
/// <param name="Headers">
///     The headers to send with the request. They carry the metadata of the file, and some of them take part in the
///     signature, so a request without them is rejected or stores the file without its metadata.
/// </param>
public record PresignedUploadUrl(string Url, IReadOnlyDictionary<string, string> Headers);
