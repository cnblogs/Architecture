namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     <see cref="IFileProvider"/> backed by an object storage service. It extends <see cref="IFileProvider"/> and
///     <see cref="IFileDeliveryProvider"/> with object metadata, acl on save, presigned upload, public url and server side copy.
/// </summary>
public interface IObjectStorageProvider : IFileProvider, IFileDeliveryProvider
{
    /// <summary>
    ///     Save file to given filename, with the metadata and access control list in <paramref name="options" />,
    ///     so the file is stored with its final metadata and acl in a single request.
    /// </summary>
    /// <param name="filename">The path to save file to.</param>
    /// <param name="filestream">The file content.</param>
    /// <param name="options">The metadata and acl of the file.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>The etag and the hashes of the stored file, so it can be indexed without reading its metadata back.</returns>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to save the file.</exception>
    Task<FileHashes> SaveFileAsync(
        string filename,
        Stream filestream,
        SaveFileOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Get presigned url to access the file, the response headers are overridden by <paramref name="options" />,
    ///     e.g. display the file inline with a private cache policy.
    /// </summary>
    /// <param name="filename">The file filename.</param>
    /// <param name="duration">Duration of url availability.</param>
    /// <param name="options">The response headers to override, null to use the headers stored with the file.</param>
    /// <returns>The presigned url to access the file.</returns>
    Task<string> GetPresignedUrlAsync(string filename, TimeSpan duration, PresignedUrlOptions? options = null);

    /// <summary>
    ///     Get presigned url to upload the file directly, so the content does not pass through the application server.
    ///     The caller must send every header in <see cref="PresignedUploadUrl.Headers" /> when uploading.
    /// </summary>
    /// <param name="filename">The path to save file to.</param>
    /// <param name="duration">Duration of url availability.</param>
    /// <param name="options">The metadata and acl of the file.</param>
    /// <returns>The presigned url and the headers to send when uploading.</returns>
    Task<PresignedUploadUrl> GetUploadUrlAsync(string filename, TimeSpan duration, SaveFileOptions options);

    /// <summary>
    ///     Get presigned url to upload the file directly, the storage rejects the upload unless the content matches
    ///     <paramref name="contentMd5" />, so the stored file always has the md5 the caller declared. This makes a file
    ///     uploaded this way safe to index by its md5 and reuse for later uploads of the same content.
    /// </summary>
    /// <param name="filename">The path to save file to.</param>
    /// <param name="duration">Duration of url availability.</param>
    /// <param name="options">The metadata and acl of the file.</param>
    /// <param name="contentMd5">The md5 of the file content in hex, case-insensitive.</param>
    /// <returns>The presigned url and the headers to send when uploading.</returns>
    /// <exception cref="FormatException">Throw if <paramref name="contentMd5" /> is not a 32-character hex string.</exception>
    Task<PresignedUploadUrl> GetUploadUrlAsync(string filename, TimeSpan duration, SaveFileOptions options, string contentMd5);

    /// <summary>
    ///     Get the public url of the file, it is readable only when everyone can read the file,
    ///     e.g. a file saved with <see cref="FileAcl.PublicRead" />.
    /// </summary>
    /// <param name="filename">The file filename.</param>
    /// <returns>The public url that never expires.</returns>
    string GetPublicUrl(string filename);

    /// <summary>
    ///     Get the metadata of the file, including the hashes of its content, without downloading the content.
    /// </summary>
    /// <param name="filename">The file filename.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>The metadata of the file, null if the file does not exist.</returns>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to read the metadata.</exception>
    Task<FileMetadata?> GetFileMetadataAsync(string filename, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Copy the file to another filename inside the storage, the content does not pass through the application,
    ///     so a file that is already stored can be saved under a new filename without uploading it again.
    /// </summary>
    /// <param name="sourceFilename">The file to copy.</param>
    /// <param name="destinationFilename">The path to copy the file to, an existing file there is overwritten.</param>
    /// <param name="options">
    ///     The metadata and acl of the new file, the given headers replace the ones of the source file while a null
    ///     <see cref="SaveFileOptions.ContentType" /> keeps the content type of the source file.
    ///     Null to copy the metadata and acl of the source file.
    /// </param>
    /// <param name="sourceETag">
    ///     Copy only if the etag of <paramref name="sourceFilename" /> is still this value, e.g. the one read earlier with
    ///     <see cref="GetFileMetadataAsync" />, so a source file that has been overwritten or deleted in the meantime is
    ///     not copied by mistake. Null to skip the check.
    /// </param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>
    ///     The etag of the new file, or null when <paramref name="sourceETag" /> is given but the source file no longer
    ///     exists or no longer has that etag, in which case nothing is copied.
    /// </returns>
    /// <exception cref="FileNotFoundException">
    ///     Throw if the source file does not exist and <paramref name="sourceETag" /> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to copy the file.</exception>
    Task<string?> CopyFileAsync(
        string sourceFilename,
        string destinationFilename,
        SaveFileOptions? options = null,
        string? sourceETag = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Compute the CRC64 of the content the way the storage does, so a content the application holds can be compared
    ///     with <see cref="FileHashes.Crc64" /> or <see cref="FileMetadata.Crc64" /> to tell a stored file is intact,
    ///     e.g. one that was uploaded in parts directly from a client. The stream is read from its current position to
    ///     the end and stays open.
    /// </summary>
    /// <param name="content">The content to hash.</param>
    /// <returns>The CRC64 of the content.</returns>
    /// <exception cref="NotSupportedException">Throw if the provider has no such hash.</exception>
    ulong ComputeCrc64(Stream content)
        => throw new NotSupportedException($"[{GetType().Name}] Computing crc64 is not supported.");

    /// <summary>
    ///     Initiate a multipart upload, so the parts can be uploaded directly with <see cref="GetPartUploadUrlsAsync" />.
    ///     The metadata in <paramref name="options" /> is written here, the acl is written when
    ///     <see cref="CompleteMultipartUploadAsync" /> is called.
    /// </summary>
    /// <param name="filename">The path to save file to.</param>
    /// <param name="options">The metadata and acl of the file, keep it for <see cref="CompleteMultipartUploadAsync" />.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>The id of the multipart upload.</returns>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to initiate the upload.</exception>
    Task<string> InitiateMultipartUploadAsync(
        string filename,
        SaveFileOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Get presigned urls to upload parts <paramref name="startPartNumber" /> to
    /// <paramref name="startPartNumber" /> + <paramref name="partCount" /> - 1 directly, the part size is up to the caller.
    /// </summary>
    /// <param name="filename">The path to save file to.</param>
    /// <param name="uploadId">The id returned by <see cref="InitiateMultipartUploadAsync" />.</param>
    /// <param name="startPartNumber">The number of the first part, starts from 1.</param>
    /// <param name="partCount">The number of parts to get urls for.</param>
    /// <param name="duration">Duration of url availability.</param>
    /// <returns>The presigned url of each part, with its part number.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Throw if <paramref name="startPartNumber" /> or <paramref name="partCount" /> is less than 1.
    /// </exception>
    Task<IList<PresignedPartUrl>> GetPartUploadUrlsAsync(
        string filename,
        string uploadId,
        int startPartNumber,
        int partCount,
        TimeSpan duration);

    /// <summary>
    ///     Complete the multipart upload, the uploaded parts are merged into the file and the acl in
    /// <paramref name="options" /> is applied. The file becomes visible only after this, with its final acl.
    /// </summary>
    /// <param name="filename">The path to save file to.</param>
    /// <param name="uploadId">The id returned by <see cref="InitiateMultipartUploadAsync" />.</param>
    /// <param name="parts">The uploaded parts with their etags.</param>
    /// <param name="options">The same options passed to <see cref="InitiateMultipartUploadAsync" />.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>
    ///     The etag and the hashes of the stored file. <see cref="FileHashes.Md5" /> is always null, as the storage has
    ///     no md5 for a file uploaded in parts.
    /// </returns>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to complete the upload.</exception>
    Task<FileHashes> CompleteMultipartUploadAsync(
        string filename,
        string uploadId,
        IList<UploadedPart> parts,
        SaveFileOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Abort the multipart upload and drop the uploaded parts, call it when the upload is given up.
    /// </summary>
    /// <param name="filename">The path to save file to.</param>
    /// <param name="uploadId">The id returned by <see cref="InitiateMultipartUploadAsync" />.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>A <see cref="Task"/> that completes when the upload is aborted.</returns>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to abort the upload.</exception>
    Task AbortMultipartUploadAsync(string filename, string uploadId, CancellationToken cancellationToken = default);
}
