using System;
using System.Collections.Generic;

namespace ParityProof.Core.Models;

public sealed record VerificationProgress(
    string CurrentFile,
    int ProcessedFiles,
    int TotalFiles,
    long ProcessedBytes,
    long TotalBytes,
    string Phase,
    long CurrentFileBytes = 0,
    long CurrentFileProcessedBytes = 0,
    double MegaBytesPerSecond = 0.0,
    TimeSpan EstimatedTimeRemaining = default,
    bool IsPaused = false,
    double ScanRateFilesPerSecond = 0.0,
    string? MultiDriveThroughputText = null,
    IReadOnlyDictionary<string, double>? DeviceThroughputs = null,
    IReadOnlyList<StageProgressInfo>? Stages = null,
    SourceTelemetryInfo? SourceTelemetry = null,
    IReadOnlyList<DestinationTelemetryInfo>? DestinationTelemetries = null)
{
    /// <summary>
    /// The files on the card, in the order of the final results. Empty until every folder has been scanned, and in
    /// reports of the duplicate scan. All other reports have the same list, so one is enough to place any result.
    /// </summary>
    public IReadOnlyList<MediaFile> Files { get; init; } = [];

    /// <summary>
    /// The files that finished since the previous report, in no particular order. Each file is in exactly one report,
    /// so a report that is skipped or replaced by a newer one loses its results.
    /// </summary>
    public IReadOnlyList<FinishedFile> FinishedFiles { get; init; } = [];
}

