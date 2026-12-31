namespace ParityProof.App.ViewModels;

/// <summary>
/// How many files of a backup were counted as checked while the results are not known yet.
/// </summary>
/// <param name="FileCount">Zero while the number of files is not known.</param>
public sealed record ParityStripProgress(string BackupName, int CheckedCount, int FileCount);
