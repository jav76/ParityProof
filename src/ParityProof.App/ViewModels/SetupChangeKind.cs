namespace ParityProof.App.ViewModels;

/// <summary>
/// Which results a <see cref="SetupChange"/> can be about.
/// </summary>
public enum SetupChangeKind
{
    /// <summary>
    /// All results.
    /// </summary>
    Any,

    /// <summary>
    /// All results, except those of the same folder: its path can be written in several ways.
    /// </summary>
    CardPath,

    /// <summary>
    /// The folder of the card is not there. This is reported after every look, so usually there are no results.
    /// </summary>
    CardNotFound,

    /// <summary>
    /// Only results that used the backup.
    /// </summary>
    BackupConnection
}
