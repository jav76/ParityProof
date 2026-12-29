using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Models;

namespace ParityProof.App.Operations;

/// <summary>
/// One engine report, in the form every kind of operation shares.
/// </summary>
/// <param name="TimeLeft">The engine's own estimate in a new report, and the smoothed one in a snapshot.</param>
/// <param name="Drives">Null keeps the drives already known. An empty list removes them.</param>
public sealed record OperationProgress(
    string Phase = "",
    string CurrentFile = "",
    int FilesDone = 0,
    int FilesTotal = 0,
    long BytesDone = 0,
    long BytesTotal = 0,
    long CurrentFileBytesDone = 0,
    long CurrentFileBytesTotal = 0,
    double MegabytesPerSecond = 0,
    double FilesPerSecond = 0,
    string? MultiDriveSpeedText = null,
    TimeSpan TimeLeft = default,
    IReadOnlyList<DriveReading>? Drives = null,
    bool IsPaused = false)
{
    private const string CARD_DRIVE_ID = "card";
    private const string CARD_DRIVE_NAME = "Card";

    public static OperationProgress From(VerificationProgress report) => new(
        Phase: report.Phase,
        CurrentFile: report.CurrentFile,
        FilesDone: report.ProcessedFiles,
        FilesTotal: report.TotalFiles,
        BytesDone: report.ProcessedBytes,
        BytesTotal: report.TotalBytes,
        CurrentFileBytesDone: report.CurrentFileProcessedBytes,
        CurrentFileBytesTotal: report.CurrentFileBytes,
        MegabytesPerSecond: report.MegaBytesPerSecond,
        FilesPerSecond: report.ScanRateFilesPerSecond,
        MultiDriveSpeedText: report.MultiDriveThroughputText,
        TimeLeft: report.EstimatedTimeRemaining,
        Drives: ReadDrives(report.SourceTelemetry, report.DestinationTelemetries, report.TotalFiles),
        IsPaused: report.IsPaused);

    public static OperationProgress From(CopyProgressInfo report) => new(
        Phase: $"Copying: {report.CurrentFileName}",
        CurrentFile: report.CurrentFileName,
        FilesDone: report.FilesCompleted,
        FilesTotal: report.TotalFiles,
        BytesDone: report.CopiedBytes,
        BytesTotal: report.TotalBytes,
        CurrentFileBytesDone: report.CurrentFileCopiedBytes,
        CurrentFileBytesTotal: report.CurrentFileBytes,
        MegabytesPerSecond: report.MegaBytesPerSecond,
        TimeLeft: report.EstimatedTimeRemaining,
        Drives: ReadDrives(report.SourceTelemetry, report.DestinationTelemetries, report.TotalFiles),
        IsPaused: report.IsPaused);

    private static IReadOnlyList<DriveReading>? ReadDrives(
        SourceTelemetryInfo? card,
        IReadOnlyList<DestinationTelemetryInfo>? backups,
        int totalFiles)
    {
        List<DriveReading> drives = new();
        if (card is not null)
        {
            drives.Add(new DriveReading(
                CARD_DRIVE_ID,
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
