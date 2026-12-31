namespace ParityProof.App.ViewModels;

/// <summary>
/// Whether a backup can be used now. Only <see cref="Connected"/> means yes.
/// </summary>
public enum BackupAvailability
{
    Checking,
    Connected,
    NotConnected,

    /// <summary>
    /// The folder exists, but not on the drive that it was on before.
    /// </summary>
    DifferentDrive,

    /// <summary>
    /// The Flatpak sandbox keeps the folder from being checked reliably.
    /// </summary>
    Blocked
}
