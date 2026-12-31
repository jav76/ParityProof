namespace ParityProof.Core.Interfaces;

/// <summary>
/// Tells volumes apart, so that another drive at the path of a backup is noticed.
/// </summary>
public interface IVolumeIdentifier
{
    /// <summary>
    /// Returns an ID that a volume keeps when it is connected again, or null when the volume has none that this app can
    /// read. That is normal for network shares. Never throws, but can block for as long as the drive takes to answer.
    /// </summary>
    /// <param name="realPath">An existing folder, without links in its path.</param>
    string? GetVolumeId(string realPath);
}
