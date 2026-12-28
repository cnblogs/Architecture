namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     <see cref="IFileProvider"/> backed by an object storage service. It extends <see cref="IFileProvider"/> and
///     <see cref="IFileDeliveryProvider"/> with object metadata, acl on save, presigned upload and public url.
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
    /// <returns>A <see cref="Task"/> that completes when the file is saved.</returns>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to save the file.</exception>
    Task SaveFileAsync(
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
    ///     Get the public url of the file, it is readable only when everyone can read the file,
    ///     e.g. a file saved with <see cref="FileAcl.PublicRead" />.
    /// </summary>
    /// <param name="filename">The file filename.</param>
    /// <returns>The public url that never expires.</returns>
    string GetPublicUrl(string filename);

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
    /// <returns>A <see cref="Task"/> that completes when the file is saved.</returns>
    /// <exception cref="InvalidOperationException">Throw if the storage fails to complete the upload.</exception>
    Task CompleteMultipartUploadAsync(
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
