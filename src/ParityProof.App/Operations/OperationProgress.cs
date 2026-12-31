using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.App.Operations;

/// <summary>
/// One engine report, in the form every kind of operation shares.
/// </summary>
/// <param name="TimeLeft">The engine's own estimate in a new report, and the smoothed one in a snapshot.</param>
/// <param name="Drives">Null keeps the drives already known. An empty list removes them.</param>
public sealed record OperationProgress(
    string CurrentFile = "",
    OperationPhase Phase = OperationPhase.Starting,
    int FilesDone = 0,
    int FilesTotal = 0,
    long BytesDone = 0,
    long BytesTotal = 0,
    long CurrentFileBytesDone = 0,
    long CurrentFileBytesTotal = 0,
    double MegabytesPerSecond = 0,
    TimeSpan TimeLeft = default,
    IReadOnlyList<DriveReading>? Drives = null,
    bool IsPaused = false)
{
    /// <summary>
    /// What a check has found so far. Null for every other operation, before a check starts and after it ends. Unlike the
    /// rest of the report, it goes on changing.
    /// </summary>
    public LiveResults? LiveResults { get; init; }

    private const string CARD_DRIVE_NAME = "Card";

    public static OperationProgress From(VerificationProgress report) => new(
        CurrentFile: report.CurrentFile,
        Phase: ReadPhase(report),
        FilesDone: report.ProcessedFiles,
        FilesTotal: report.TotalFiles,
        BytesDone: report.ProcessedBytes,
        BytesTotal: report.TotalBytes,
        CurrentFileBytesDone: report.CurrentFileProcessedBytes,
        CurrentFileBytesTotal: report.CurrentFileBytes,
        MegabytesPerSecond: report.MegaBytesPerSecond,
        TimeLeft: report.EstimatedTimeRemaining,
        Drives: ReadDrives(report.SourceTelemetry, report.DestinationTelemetries, report.TotalFiles),
        IsPaused: report.IsPaused);

    /// <param name="backupNames">
    /// The names on screen by the path of the backup. The copier knows only the paths, and two can end the same.
    /// </param>
    public static OperationProgress From(CopyProgressInfo report, IReadOnlyDictionary<string, string> backupNames) => new(
        CurrentFile: report.CurrentFileName,
        Phase: OperationPhase.ProcessingFiles,
        FilesDone: report.FilesCompleted,
        FilesTotal: report.TotalFiles,
        BytesDone: report.CopiedBytes,
        BytesTotal: report.TotalBytes,
        CurrentFileBytesDone: report.CurrentFileCopiedBytes,
        CurrentFileBytesTotal: report.CurrentFileBytes,
        MegabytesPerSecond: report.MegaBytesPerSecond,
        TimeLeft: report.EstimatedTimeRemaining,
        Drives: ReadDrives(
            report.SourceTelemetry,
            report.DestinationTelemetries?
                .Select(backup => backup with
                {
                    DestinationName = backupNames.GetValueOrDefault(backup.RootPath, backup.DestinationName)
                })
                .ToList(),
            report.TotalFiles),
        IsPaused: report.IsPaused);

    private static OperationPhase ReadPhase(VerificationProgress report)
    {
        if (report.Stages?.Any(stage => stage is { Id: PipelineStageId.DuplicateAnalysis, Status: StageStatus.Running }) == true)
        {
            return OperationPhase.LookingForDuplicates;
        }

        return report.TotalFiles == 0 ? OperationPhase.LookingForFiles : OperationPhase.ProcessingFiles;
    }

    private static IReadOnlyList<DriveReading>? ReadDrives(
        SourceTelemetryInfo? card,
        IReadOnlyList<DestinationTelemetryInfo>? backups,
        int totalFiles)
    {
        List<DriveReading> drives = new();
        if (card is not null)
        {
            drives.Add(new DriveReading(
                DriveReading.CARD_ID,
                CARD_DRIVE_NAME,
                card.ScanStatus,
                card.ScanFilesCount,
                card.HashStatus,
                card.SpeedMbPerSec));
        }

        drives.AddRange((backups ?? []).Select(backup => new DriveReading(
            backup.DestinationId,
            backup.DestinationName,
            backup.ScanStatus,
            backup.ScanFilesCount,
            backup.VerifyStatus,
            backup.SpeedMbPerSec)));

        // Files are being processed but no drive is measured (duplicate analysis), so old speeds would be stale.
        // Scans also send reports without drive data, but those have no total yet.
        return drives.Count == 0 && totalFiles == 0 ? null : drives;
    }
}
