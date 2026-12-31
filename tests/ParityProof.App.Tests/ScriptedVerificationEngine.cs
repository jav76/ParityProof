using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;

namespace ParityProof.App.Tests;

/// <summary>
/// Finishes at once with the given files, or reports progress and keeps running until it is cancelled or told to finish.
/// </summary>
internal sealed class ScriptedVerificationEngine : IVerificationEngine
{
    private const long FILE_LENGTH = 47_000_000;
    private const long BYTES_PER_GIGABYTE = 1_000_000_000;

    private readonly TaskCompletionSource _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action? _reportPause;
    private Action<int[]>? _reportFinishedFiles;

    public bool KeepRunning { get; set; }

    /// <summary>
    /// One file per entry, with that status on every backup.
    /// </summary>
    public IReadOnlyList<MediaStatus> Files { get; set; } = Array.Empty<MediaStatus>();

    /// <summary>
    /// Replaces the status of a file on one backup. Gets the index of the file and of the backup, and returns null for
    /// no result.
    /// </summary>
    public Func<int, int, MediaStatus?>? StatusOnBackup { get; set; }

    /// <summary>
    /// Replaces the path below the card and the size of a file. Gets the index of the file.
    /// </summary>
    public Func<int, (string RelativePath, long Length)>? PathAndLength { get; set; }

    /// <summary>
    /// Replaces the safety status that follows from the files.
    /// </summary>
    public OverallSafetyStatus? SafetyStatus { get; set; }

    /// <summary>
    /// Ends the check with this error instead of a result.
    /// </summary>
    public Exception? Failure { get; set; }

    public IReadOnlyList<SkippedFileType> SkippedFileTypes { get; set; } = [];

    public IReadOnlyList<string> UnreadableFolders { get; set; } = [];

    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(41);

    public void Finish() => _finish.SetResult();

    /// <summary>
    /// Reports that a requested pause was reached.
    /// </summary>
    public void ReportPause() => _reportPause?.Invoke();

    /// <summary>
    /// Reports these files of <see cref="Files"/> as finished while the check keeps running. The first one is number 0.
    /// </summary>
    public void ReportFinishedFiles(params int[] fileIndexes) => _reportFinishedFiles?.Invoke(fileIndexes);

    public async Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
        string sourcePath,
        IReadOnlyList<BackupDestination> destinations,
        VerificationMode mode,
        FilterPreset filterPreset,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        bool scanDuplicates = false)
    {
        List<VerificationResultItem>? results = null;
        if (KeepRunning)
        {
            VerificationProgress report = CreateRunningReport(sourcePath, destinations);
            _reportPause = () => progress?.Report(report with { IsPaused = true });
            _reportFinishedFiles = fileIndexes =>
            {
                results ??= CreateResults(sourcePath, destinations);
                progress?.Report(report with
                {
                    Files = results.Select(result => result.SourceFile).ToList(),
                    FinishedFiles = fileIndexes.Select(index => new FinishedFile(index, results[index])).ToList()
                });
            };
            progress?.Report(report);
            await _finish.Task.WaitAsync(cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        results ??= CreateResults(sourcePath, destinations);
        int verified = results.Count(item => item.OverallStatus == FileOverallStatus.Verified);
        int missing = results.Count(item => item.OverallStatus == FileOverallStatus.Missing);
        int corrupt = results.Count(item => item.OverallStatus == FileOverallStatus.Corrupt);

        VerificationSummary summary = new(
            TimestampUtc: DateTime.UtcNow,
            SourcePath: sourcePath,
            Mode: mode,
            TotalFiles: results.Count,
            TotalBytes: results.Count * FILE_LENGTH,
            FullyVerifiedFiles: verified,
            PartiallyVerifiedFiles: results.Count - verified - missing - corrupt,
            MissingFiles: missing,
            CorruptFiles: corrupt,
            SafetyStatus: SafetyStatus ??
                (verified == results.Count ? OverallSafetyStatus.SafeToFormat : OverallSafetyStatus.UnsafeToFormat),
            Duration: Duration)
        {
            SkippedFileTypes = SkippedFileTypes,
            UnreadableFolders = UnreadableFolders
        };
        return (summary, results);
    }

    private List<VerificationResultItem> CreateResults(string sourcePath, IReadOnlyList<BackupDestination> destinations) =>
        Files.Select((status, index) => CreateResult(sourcePath, destinations, status, index)).ToList();

    private VerificationResultItem CreateResult(
        string sourcePath,
        IReadOnlyList<BackupDestination> destinations,
        MediaStatus status,
        int index)
    {
        (string relativePath, long length) =
            PathAndLength?.Invoke(index) ?? ($"DCIM/100EOSR5/IMG_{index + 1:0000}.CR3", FILE_LENGTH);
        MediaFile file = new(
            relativePath,
            Path.Combine(sourcePath, relativePath),
            length,
            new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            MediaCategory.PhotoRaw);
        Dictionary<string, FileMatchStatus> statuses = new();
        for (int backup = 0; backup < destinations.Count; backup++)
        {
            if ((StatusOnBackup is null ? status : StatusOnBackup(index, backup)) is { } backupStatus)
            {
                BackupDestination destination = destinations[backup];
                statuses[destination.Id] = new FileMatchStatus(destination.Id, destination.RootPath, backupStatus);
            }
        }

        return new VerificationResultItem(file, statuses);
    }

    private static VerificationProgress CreateRunningReport(
        string sourcePath,
        IReadOnlyList<BackupDestination> destinations) => new(
        CurrentFile: "DCIM/100EOSR5/IMG_0412.CR3",
        ProcessedFiles: 412,
        TotalFiles: 1169,
        ProcessedBytes: 19 * BYTES_PER_GIGABYTE,
        TotalBytes: 57 * BYTES_PER_GIGABYTE,
        Phase: "Verifying: DCIM/100EOSR5/IMG_0412.CR3",
        MegaBytesPerSecond: 412.6,
        EstimatedTimeRemaining: TimeSpan.FromSeconds(94),
        SourceTelemetry: new SourceTelemetryInfo(
            Path: sourcePath,
            ScanStatus: "COMPLETE",
            ScanFilesCount: 1169,
            ScanBytesCount: 57 * BYTES_PER_GIGABYTE,
            ScanSpeed: 0,
            IndexStatus: "INDEXED",
            HashStatus: "HASHING",
            Percentage: 33,
            ProcessedBytes: 19 * BYTES_PER_GIGABYTE,
            TotalBytes: 57 * BYTES_PER_GIGABYTE,
            SpeedMbPerSec: 206.3),
        DestinationTelemetries: destinations.Select(destination => new DestinationTelemetryInfo(
            DestinationId: destination.Id,
            DestinationName: destination.Name,
            RootPath: destination.RootPath,
            ScanStatus: "COMPLETE",
            ScanFilesCount: 1169,
            ScanBytesCount: 57 * BYTES_PER_GIGABYTE,
            ScanSpeed: 0,
            IndexStatus: "INDEXED",
            VerifyStatus: "VERIFYING",
            Percentage: 33,
            VerifiedFiles: 412,
            TotalFiles: 1169,
            BytesRead: 19 * BYTES_PER_GIGABYTE,
            SpeedMbPerSec: 181.7,
            StatusText: string.Empty)).ToList());
}
