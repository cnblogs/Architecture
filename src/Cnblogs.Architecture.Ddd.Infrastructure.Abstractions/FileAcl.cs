namespace Cnblogs.Architecture.Ddd.Infrastructure.Abstractions;

/// <summary>
///     The access control list (ACL) of a file.
/// </summary>
public enum FileAcl
{
    /// <summary>
    ///     The file inherits the ACL of the bucket it is stored in, this is the ACL of a file when it is created.
    /// </summary>
    Default,

    /// <summary>
    ///     Only the owner of the file can read it.
    /// </summary>
    Private,

    /// <summary>
    ///     Everyone can read the file, only the owner can write it.
    /// </summary>
    PublicRead
}
