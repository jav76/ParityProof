namespace ParityProof.App.ViewModels;

/// <summary>
/// How many files of a backup were counted as checked while the results are not known yet.
/// </summary>
/// <param name="FileCount">Zero while the number of files is not known.</param>
public sealed record ParityStripProgress(string BackupName, int CheckedCount, int FileCount)
{
    /// <summary>
    /// There is a result, but it is not shown while duplicates are looked for. The lane is then empty.
    /// </summary>
    public bool IsResultHidden { get; init; }
}
