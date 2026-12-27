namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     File provider that can create public url for user to download
/// </summary>
public interface IFileDeliveryProvider
{
    /// <summary>
    ///     Get public url to download with validate time.
    /// </summary>
    /// <param name="filename">The file filename.</param>
    /// <param name="duration">Duration of url availability.</param>
    /// <returns>The url to download the file.</returns>
    Task<string> GetDownloadUrlAsync(string filename, TimeSpan duration);

    /// <summary>
    ///     Get public url to download with validate time, the file is saved as <paramref name="downloadFileName" /> when downloading.
    /// </summary>
    /// <param name="filename">The file filename.</param>
    /// <param name="duration">Duration of url availability.</param>
    /// <param name="downloadFileName">The file name used when saving the file.</param>
    /// <returns>The url to download the file.</returns>
    /// <remarks>
    ///     The default implementation ignores <paramref name="downloadFileName" /> and delegates to
    ///     <see cref="GetDownloadUrlAsync(string, TimeSpan)" />, so providers that can not override the response headers keep working.
    /// </remarks>
    Task<string> GetDownloadUrlAsync(string filename, TimeSpan duration, string downloadFileName)
        => GetDownloadUrlAsync(filename, duration);

    /// <summary>
    ///     Set the access control list (ACL) of the file.
    /// </summary>
    /// <param name="filename">The file filename.</param>
    /// <param name="acl">The ACL to set.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <exception cref="NotSupportedException">Throw if the provider does not support setting ACL.</exception>
    Task SetFileAclAsync(string filename, FileAcl acl, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"[{GetType().Name}] Setting file acl is not supported.");
}
