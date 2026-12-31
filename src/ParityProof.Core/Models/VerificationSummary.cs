using System;
using System.Collections.Generic;
using ParityProof.Core.Enums;

namespace ParityProof.Core.Models;

public sealed record VerificationSummary(
    DateTime TimestampUtc,
    string SourcePath,
    VerificationMode Mode,
    int TotalFiles,
    long TotalBytes,
    int FullyVerifiedFiles,
    int PartiallyVerifiedFiles,
    int MissingFiles,
    int CorruptFiles,
    OverallSafetyStatus SafetyStatus,
    TimeSpan Duration,
    DuplicateAnalysisResult? DuplicateAnalysis = null)
{
    /// <summary>
    /// Folders on the card that could not be read completely, relative to <see cref="SourcePath"/> ("." is the card
    /// itself). Files in them may not have been checked, so the card is never safe while there are any.
    /// </summary>
    public IReadOnlyList<string> UnreadableFolders { get; init; } = [];

    /// <summary>
    /// Files on the card that were not checked because the file filter leaves out their type. Photos,
    /// videos and recordings come first, then sidecars.
    /// </summary>
    public IReadOnlyList<SkippedFileType> SkippedFileTypes { get; init; } = [];

    /// <summary>
    /// Null when the check was not started for a list of backups that the user has set up.
    /// </summary>
    public BackupCoverage? Backups { get; init; }

    /// <summary>
    /// Adds which backups were checked. A card is never safe when one of them should have been checked and was not.
    /// </summary>
    public VerificationSummary WithBackups(BackupCoverage backups) => this with
    {
        Backups = backups,
        SafetyStatus = SafetyStatus == OverallSafetyStatus.SafeToFormat && backups.NotConnected.Count > 0
            ? OverallSafetyStatus.NotFullyChecked
            : SafetyStatus
    };

    public string GetFolderLabel(string folder) => folder == "." ? SourcePath : folder;
}
