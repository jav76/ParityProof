using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
using ParityProof.Core.Utils;
using ParityProof.Engine.IO;
using ParityProof.Platform.Diagnostics;

namespace ParityProof.Engine.Matching;

public sealed class MultiDestinationVerifier : IVerificationEngine
{
    public const int PROGRESS_REPORT_INTERVAL_MS = 50;
    public const int PERSISTENCE_FLUSH_INTERVAL_MS = 1000;
    public const int PERSISTENCE_BATCH_CAPACITY = 500;
    public const double SLIDING_WINDOW_DURATION_SECONDS = 5.0;
    public const double ETA_SLIDING_WINDOW_DURATION_SECONDS = 10.0;
    public const double ETA_DAMPING_FACTOR = 0.85;
    public const double ETA_CUMULATIVE_WEIGHT = 0.80;
    public const double ETA_WARMUP_PERIOD_SECONDS = 1.5;

    private readonly ContentAddressedMatcher _matcher;
    private readonly IIndexCache? _cache;
    private readonly IDuplicateAnalyzer _duplicateAnalyzer;

    public MultiDestinationVerifier(
        IIndexCache? cache = null,
        IDuplicateAnalyzer? duplicateAnalyzer = null)
    {
        _cache = cache;
        _matcher = new ContentAddressedMatcher(cache);
        _duplicateAnalyzer = duplicateAnalyzer ?? new DuplicateAnalyzer(cache);
    }

    [LogMethod]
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
        Stopwatch stopwatch = Stopwatch.StartNew();
        DateTime startTimeUtc = DateTime.UtcNow;

        List<BackupDestination> activeDestinations = destinations.Where(d => d.IsEnabled).ToList();
        if (activeDestinations.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != activeDestinations.Count)
        {
            throw new ArgumentException("Duplicate destination IDs detected in verification request.", nameof(destinations));
        }

        SourceTelemetryInfo initialSrcTelemetry = new(
            Path: sourcePath,
            ScanStatus: "SCANNING",
            ScanFilesCount: 0,
            ScanBytesCount: 0,
            ScanSpeed: 0.0,
            IndexStatus: "PENDING",
            HashStatus: "PENDING",
            Percentage: 0.0,
            ProcessedBytes: 0,
            TotalBytes: 0,
            SpeedMbPerSec: 0.0);

        List<DestinationTelemetryInfo> initialDestTelemetries = new(activeDestinations.Count);
        foreach (BackupDestination d in activeDestinations)
        {
            initialDestTelemetries.Add(new DestinationTelemetryInfo(
                DestinationId: d.Id,
                DestinationName: d.Name,
                RootPath: d.RootPath,
                ScanStatus: "PENDING",
                ScanFilesCount: 0,
                ScanBytesCount: 0,
                ScanSpeed: 0.0,
                IndexStatus: "PENDING",
                VerifyStatus: "PENDING",
                Percentage: 0.0,
                VerifiedFiles: 0,
                TotalFiles: 0,
                BytesRead: 0,
                SpeedMbPerSec: 0.0,
                StatusText: "Pending scan..."));
        }

        progress?.Report(new VerificationProgress(
            CurrentFile: sourcePath,
            ProcessedFiles: 0,
            TotalFiles: 0,
            ProcessedBytes: 0,
            TotalBytes: 0,
            Phase: "Scanning Source Directory...",
            Stages: new StageProgressInfo[]
            {
                new(
                    Id: PipelineStageId.Discovery,
                    Title: "Media Discovery",
                    Status: StageStatus.Running,
                    Percentage: 0.0,
                    ProcessedUnits: 0,
                    TotalUnits: 0,
                    ProgressText: "Scanning source and destination directories...",
                    TelemetryText: "-- files/s",
                    IsIndeterminate: true),
                new(
                    Id: PipelineStageId.Hashing,
                    Title: "Source Hashing",
                    Status: StageStatus.Pending,
                    Percentage: 0.0,
                    ProcessedUnits: 0,
                    TotalUnits: 0,
                    ProgressText: "Waiting for discovery...",
                    TelemetryText: "-- MB/s"),
                new(
                    Id: PipelineStageId.DestinationMatching,
                    Title: "Destination Verification",
                    Status: StageStatus.Pending,
                    Percentage: 0.0,
                    ProcessedUnits: 0,
                    TotalUnits: 0,
                    ProgressText: "Waiting for discovery...",
                    TelemetryText: "-- MB/s")
            },
            SourceTelemetry: initialSrcTelemetry,
            DestinationTelemetries: initialDestTelemetries));

        // Launch concurrent directory scans across source media and all active backup targets simultaneously
        ConcurrentBag<string> unreadableFolderBag = new();
        ConcurrentDictionary<string, (int Count, bool HasLargeFiles)> skippedFiles = new();
        Task<IReadOnlyList<MediaFile>> sourceScanTask = FastDirectoryScanner.ScanDirectoryAsync(
            sourcePath,
            filterPreset,
            phaseName: "Scanning Source Directory",
            referenceTotalFiles: 0,
            referenceTotalBytes: 0,
            progress: progress,
            cancellationToken: cancellationToken,
            pauseToken: pauseToken,
            onUnreadableDirectory: unreadableFolderBag.Add,
            onSkippedFile: (extension, length) =>
            {
                bool isLarge = length > SkippedFileType.MAX_CAMERA_FILE_BYTES;
                skippedFiles.AddOrUpdate(
                    SkippedFileType.NormalizeExtension(extension),
                    (1, isLarge),
                    (_, files) => (files.Count + 1, files.HasLargeFiles || isLarge));
            });

        Task<(BackupDestination Dest, IReadOnlyList<MediaFile> Files)>[] destScanTasks = activeDestinations
            .Select(async dest =>
            {
                IReadOnlyList<MediaFile> files = await FastDirectoryScanner.ScanDirectoryAsync(
                    dest.RootPath,
                    filterPreset,
                    phaseName: $"Scanning: {dest.Name}",
                    referenceTotalFiles: 0,
                    referenceTotalBytes: 0,
                    progress: progress,
                    cancellationToken: cancellationToken,
                    pauseToken: pauseToken,
                    destinationId: dest.Id,
                    destinationName: dest.Name,
                    excludedDirectory: sourcePath).ConfigureAwait(false);
                return (dest, files);
            })
            .ToArray();

        await Task.WhenAll(destScanTasks.Cast<Task>().Append(sourceScanTask)).ConfigureAwait(false);

        IReadOnlyList<MediaFile> sourceFiles = await sourceScanTask.ConfigureAwait(false);
        long totalBytes = sourceFiles.Sum(f => f.FileLength);
        int totalFiles = sourceFiles.Count;
        string[] unreadableFolders = unreadableFolderBag.Order(StringComparer.Ordinal).ToArray();
        SkippedFileType[] skippedFileTypes = skippedFiles
            .Select(entry => new SkippedFileType(entry.Key, entry.Value.Count) { HasLargeFiles = entry.Value.HasLargeFiles })
            .OrderByDescending(type => type.IsMedia())
            .ThenBy(type => MediaFileTypes.GetCategory(type.Extension) == MediaCategory.Other)
            .ThenByDescending(type => type.IsUnknown())
            .ThenByDescending(type => type.FileCount)
            .ThenBy(type => type.Extension, StringComparer.Ordinal)
            .ToArray();

        if (totalFiles == 0)
        {
            stopwatch.Stop();
            VerificationSummary emptySummary = new(
                TimestampUtc: startTimeUtc,
                SourcePath: sourcePath,
                Mode: mode,
                TotalFiles: 0,
                TotalBytes: 0,
                FullyVerifiedFiles: 0,
                PartiallyVerifiedFiles: 0,
                MissingFiles: 0,
                CorruptFiles: 0,
                SafetyStatus: unreadableFolders.Length > 0
                    ? OverallSafetyStatus.UnsafeToFormat
                    : OverallSafetyStatus.NoMediaFound,
                Duration: stopwatch.Elapsed)
            {
                UnreadableFolders = unreadableFolders,
                SkippedFileTypes = skippedFileTypes
            };

            return (emptySummary, Array.Empty<VerificationResultItem>());
        }

        Dictionary<string, Dictionary<long, List<MediaFile>>> destinationIndexes = new();
        Dictionary<string, IReadOnlyList<MediaFile>> allDestinationFiles = new();
        ConcurrentDictionary<string, MediaFile> inMemoryCache = new(StringComparer.Ordinal);
        ConcurrentDictionary<string, ExceptionDispatchInfo> unreadableFiles = new(StringComparer.Ordinal);

        // Gather destination scan results
        (BackupDestination Dest, IReadOnlyList<MediaFile> Files)[] destScanResults =
            await Task.WhenAll(destScanTasks).ConfigureAwait(false);

        Dictionary<string, (int Count, long Bytes)> destScanStats = new(destScanResults.Length);
        List<MediaFile> allScannedFiles = new(sourceFiles.Count);
        allScannedFiles.AddRange(sourceFiles);

        foreach ((BackupDestination dest, IReadOnlyList<MediaFile> files) in destScanResults)
        {
            allDestinationFiles[dest.Id] = files;
            allScannedFiles.AddRange(files);
            long dBytes = 0;
            foreach (MediaFile f in files)
            {
                dBytes += f.FileLength;
            }
            destScanStats[dest.Id] = (files.Count, dBytes);
        }

        // Initialize per-device throughput tracking
        ConcurrentDictionary<string, long> driveBytesRead = new();
        driveBytesRead["SRC"] = 0;
        foreach (BackupDestination dest in activeDestinations)
        {
            driveBytesRead[dest.Id] = 0;
        }

        Dictionary<string, string> driveDisplayNames = new();
        driveDisplayNames["SRC"] = "SRC";
        foreach (BackupDestination dest in activeDestinations)
        {
            driveDisplayNames[dest.Id] = string.IsNullOrWhiteSpace(dest.Name) ? dest.Id : dest.Name;
        }

        Report(DescribeWithoutSpeeds("Preparing to compare files...", currentFile: string.Empty, 0, 0));

        // Consolidated batch pre-fetch from SQLite cache for all scanned source and destination media files
        if (_cache is not null && allScannedFiles.Count > 0)
        {
            IReadOnlyDictionary<string, MediaFile> cachedEntries =
                await _cache.GetBatchAsync(allScannedFiles, cancellationToken).ConfigureAwait(false);

            foreach (KeyValuePair<string, MediaFile> kvp in cachedEntries)
            {
                inMemoryCache[kvp.Key] = kvp.Value;
            }
        }

        // Build length-partitioned candidate lookup buckets for each active destination
        foreach ((BackupDestination dest, IReadOnlyList<MediaFile> destFiles) in destScanResults)
        {
            Dictionary<long, List<MediaFile>> indexByLength = new();
            foreach (MediaFile df in destFiles)
            {
                MediaFile fileToIndex = df;
                if (inMemoryCache.TryGetValue(df.FullPath, out MediaFile? cached))
                {
                    fileToIndex = cached;
                }

                if (!indexByLength.TryGetValue(fileToIndex.FileLength, out List<MediaFile>? bucket))
                {
                    bucket = new List<MediaFile>();
                    indexByLength[fileToIndex.FileLength] = bucket;
                }

                bucket.Add(fileToIndex);
            }

            destinationIndexes[dest.Id] = indexByLength;
        }

        // Initialize background SQLite write-behind persistence channel
        Channel<MediaFile> persistenceChannel = Channel.CreateUnbounded<MediaFile>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        // Canceled once every hash is queued, so the flusher writes what is left at once instead of at its next interval
        using CancellationTokenSource flushWaitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationToken flushWaitToken = flushWaitCts.Token;

        Task persistenceTask = Task.Run(async () =>
        {
            if (_cache is null)
            {
                return;
            }

            List<MediaFile> batch = new(PERSISTENCE_BATCH_CAPACITY);
            using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(PERSISTENCE_FLUSH_INTERVAL_MS));
            try
            {
                while (!flushWaitToken.IsCancellationRequested)
                {
                    while (persistenceChannel.Reader.TryRead(out MediaFile? item))
                    {
                        batch.Add(item);
                        if (batch.Count >= PERSISTENCE_BATCH_CAPACITY)
                        {
                            break;
                        }
                    }

                    bool mayHaveBacklog = batch.Count >= PERSISTENCE_BATCH_CAPACITY;
                    if (batch.Count > 0)
                    {
                        await _cache.UpsertBatchAsync(batch, CancellationToken.None).ConfigureAwait(false);
                        batch.Clear();
                    }

                    if (mayHaveBacklog)
                    {
                        continue;
                    }

                    try
                    {
                        await timer.WaitForNextTickAsync(flushWaitToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Logger.Warning(ex, "Background SQLite persistence flusher encountered a transient error.");
            }
            finally
            {
                // Final flush of remaining items
                while (persistenceChannel.Reader.TryRead(out MediaFile? item))
                {
                    batch.Add(item);
                }

                if (batch.Count > 0)
                {
                    try
                    {
                        await _cache.UpsertBatchAsync(batch, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Logger.Warning(ex, "Failed to commit remaining cached hashes during shutdown.");
                    }
                }
            }
        });

        // Initialize per-device concurrency throttlers tuned to storage hardware
        int sourceConcurrency = StorageMediaDetector.GetRecommendedDriveWorkers(sourcePath);
        SemaphoreSlim sourceThrottler = new(sourceConcurrency, sourceConcurrency);

        Dictionary<string, SemaphoreSlim> destinationThrottlers = new();
        foreach (BackupDestination dest in activeDestinations)
        {
            int destWorkers = StorageMediaDetector.GetRecommendedDriveWorkers(dest.RootPath);
            destinationThrottlers[dest.Id] = new SemaphoreSlim(destWorkers, destWorkers);
        }

        Dictionary<string, IReadOnlyList<FileMatchStatus>>? nameAndSizeMatches = mode == VerificationMode.SuperFast
            ? activeDestinations.ToDictionary(
                dest => dest.Id,
                dest => ContentAddressedMatcher.MatchByNameAndSize(sourceFiles, dest, allDestinationFiles[dest.Id]))
            : null;

        VerificationResultItem[] resultArray = new VerificationResultItem[totalFiles];
        ConcurrentQueue<FinishedFile> unreportedFiles = new();
        long processedFilesCount = 0;
        long processedBytesCount = 0;
        string activeVerificationFile = string.Empty;

        // Dedicated hashing stopwatch excludes directory scanning and cache loading time
        Stopwatch hashingStopwatch = Stopwatch.StartNew();
        Queue<(double Timestamp, Dictionary<string, long> DriveBytes, long ProcessedBytes)> sampleQueue = new();
        Queue<(double Timestamp, long SourceBytes, long ProcessedFiles)> etaSampleQueue = new();
        double smoothedRemainingSeconds = -1.0;

        CancellationTokenSource reporterCts = new();
        Task progressReporterTask = Task.Run(async () =>
        {
            bool isLastReport = false;
            while (!isLastReport)
            {
                try
                {
                    await Task.Delay(PROGRESS_REPORT_INTERVAL_MS, reporterCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // No file is being checked anymore. One more report has the results since the previous one.
                    isLastReport = true;
                }

                if (pauseToken.IsPaused && !isLastReport)
                {
                    hashingStopwatch.Stop();
                    sampleQueue.Clear();
                    etaSampleQueue.Clear();
                    smoothedRemainingSeconds = -1.0;
                    long pFilesPaused = Interlocked.Read(ref processedFilesCount);
                    long pBytesPaused = Interlocked.Read(ref processedBytesCount);

                    Report(DescribeWithoutSpeeds(
                        "Paused",
                        activeVerificationFile,
                        pFilesPaused,
                        pBytesPaused,
                        isPaused: true) with
                    {
                        FinishedFiles = TakeUnreportedFiles()
                    });
                    continue;
                }

                if (!hashingStopwatch.IsRunning)
                {
                    hashingStopwatch.Start();
                }

                double currentTimestamp = hashingStopwatch.Elapsed.TotalSeconds;
                long pFiles = Interlocked.Read(ref processedFilesCount);
                long pBytes = Interlocked.Read(ref processedBytesCount);

                // Snapshot current bytes per drive
                Dictionary<string, long> currentSnapshot = new(driveBytesRead.Count);
                long totalAllDrivesBytes = 0;
                foreach (KeyValuePair<string, long> kvp in driveBytesRead)
                {
                    currentSnapshot[kvp.Key] = kvp.Value;
                    totalAllDrivesBytes += kvp.Value;
                }

                sampleQueue.Enqueue((currentTimestamp, currentSnapshot, pBytes));

                // Retain samples within the 1.5s sliding window duration for the speed gauge
                while (sampleQueue.Count > 1 &&
                       (currentTimestamp - sampleQueue.Peek().Timestamp) > SLIDING_WINDOW_DURATION_SECONDS)
                {
                    sampleQueue.Dequeue();
                }

                (double oldestTimestamp, Dictionary<string, long> oldestSnapshot, _) = sampleQueue.Peek();
                double windowDeltaSeconds = currentTimestamp - oldestTimestamp;

                List<string> throughputParts = new();
                Dictionary<string, double> deviceThroughputs = new();
                double totalMbPerSec;

                if (windowDeltaSeconds >= 0.2)
                {
                    long totalDeltaBytes = 0;
                    foreach (KeyValuePair<string, long> kvp in currentSnapshot)
                    {
                        long oldDriveBytes = oldestSnapshot.TryGetValue(kvp.Key, out long val) ? val : 0;
                        long deltaDriveBytes = Math.Max(0, kvp.Value - oldDriveBytes);
                        totalDeltaBytes += deltaDriveBytes;

                        double driveMbPerSec = (deltaDriveBytes / (1024.0 * 1024.0)) / windowDeltaSeconds;
                        string displayName = driveDisplayNames.TryGetValue(kvp.Key, out string? name) ? name : kvp.Key;
                        throughputParts.Add($"{displayName}: {driveMbPerSec:F1} MB/s");
                        deviceThroughputs[displayName] = Math.Round(driveMbPerSec, 1);
                    }

                    totalMbPerSec = (totalDeltaBytes / (1024.0 * 1024.0)) / windowDeltaSeconds;
                }
                else
                {
                    double warmupSeconds = Math.Max(0.01, currentTimestamp);
                    long totalDeltaBytes = 0;
                    foreach (KeyValuePair<string, long> kvp in currentSnapshot)
                    {
                        totalDeltaBytes += kvp.Value;
                        double driveMbPerSec = (kvp.Value / (1024.0 * 1024.0)) / warmupSeconds;
                        string displayName = driveDisplayNames.TryGetValue(kvp.Key, out string? name) ? name : kvp.Key;
                        throughputParts.Add($"{displayName}: {driveMbPerSec:F1} MB/s");
                        deviceThroughputs[displayName] = Math.Round(driveMbPerSec, 1);
                    }

                    totalMbPerSec = (totalDeltaBytes / (1024.0 * 1024.0)) / warmupSeconds;
                }

                string multiDriveThroughputText = throughputParts.Count > 1
                    ? $"{string.Join(" | ", throughputParts)} (Total: {totalMbPerSec:F1} MB/s)"
                    : $"{totalMbPerSec:F1} MB/s";

                // Stabilized ETA calculation using continuous chunk streaming + dual-rate blending
                long currentSourceBytes = driveBytesRead.TryGetValue("SRC", out long sb) ? sb : pBytes;
                etaSampleQueue.Enqueue((currentTimestamp, currentSourceBytes, pFiles));

                while (etaSampleQueue.Count > 1 &&
                       (currentTimestamp - etaSampleQueue.Peek().Timestamp) > ETA_SLIDING_WINDOW_DURATION_SECONDS)
                {
                    etaSampleQueue.Dequeue();
                }

                (double etaOldestTime, long etaOldestSrcBytes, long etaOldestFiles) = etaSampleQueue.Peek();
                double etaDeltaSeconds = currentTimestamp - etaOldestTime;
                long etaDeltaBytes = Math.Max(0, currentSourceBytes - etaOldestSrcBytes);
                long etaDeltaFiles = Math.Max(0, pFiles - etaOldestFiles);

                double rawRemainingSeconds;
                if (mode == VerificationMode.Full)
                {
                    double mediumTermRate = etaDeltaSeconds >= 0.5
                        ? (etaDeltaBytes / (1024.0 * 1024.0)) / etaDeltaSeconds
                        : 0.0;

                    double cumulativeRate = currentTimestamp > 0.1
                        ? (currentSourceBytes / (1024.0 * 1024.0)) / currentTimestamp
                        : mediumTermRate;

                    double blendedRate;
                    if (mediumTermRate > 0.05 && cumulativeRate > 0.05)
                    {
                        blendedRate = (ETA_CUMULATIVE_WEIGHT * cumulativeRate) +
                                      ((1.0 - ETA_CUMULATIVE_WEIGHT) * mediumTermRate);
                    }
                    else
                    {
                        blendedRate = Math.Max(cumulativeRate, mediumTermRate);
                    }

                    long remainingBytes = Math.Max(0, totalBytes - currentSourceBytes);
                    rawRemainingSeconds = blendedRate > 0.05
                        ? (remainingBytes / (1024.0 * 1024.0)) / blendedRate
                        : 0.0;
                }
                else
                {
                    double mediumTermFileRate = etaDeltaSeconds >= 0.5
                        ? etaDeltaFiles / etaDeltaSeconds
                        : 0.0;

                    double cumulativeFileRate = currentTimestamp > 0.1
                        ? pFiles / currentTimestamp
                        : mediumTermFileRate;

                    double blendedFileRate;
                    if (mediumTermFileRate > 0.01 && cumulativeFileRate > 0.01)
                    {
                        blendedFileRate = (ETA_CUMULATIVE_WEIGHT * cumulativeFileRate) +
                                          ((1.0 - ETA_CUMULATIVE_WEIGHT) * mediumTermFileRate);
                    }
                    else
                    {
                        blendedFileRate = Math.Max(cumulativeFileRate, mediumTermFileRate);
                    }

                    long remainingFiles = Math.Max(0, totalFiles - pFiles);
                    rawRemainingSeconds = blendedFileRate > 0.01
                        ? remainingFiles / blendedFileRate
                        : 0.0;
                }

                if (currentTimestamp < ETA_WARMUP_PERIOD_SECONDS || rawRemainingSeconds <= 0.0)
                {
                    smoothedRemainingSeconds = rawRemainingSeconds;
                }
                else if (smoothedRemainingSeconds < 0.0)
                {
                    smoothedRemainingSeconds = rawRemainingSeconds;
                }
                else
                {
                    smoothedRemainingSeconds = (ETA_DAMPING_FACTOR * smoothedRemainingSeconds) +
                                               ((1.0 - ETA_DAMPING_FACTOR) * rawRemainingSeconds);
                }

                TimeSpan etaTimeSpan = (currentTimestamp >= ETA_WARMUP_PERIOD_SECONDS && smoothedRemainingSeconds > 0.0)
                    ? TimeSpan.FromSeconds(smoothedRemainingSeconds)
                    : TimeSpan.Zero;

                double srcMbPerSec = deviceThroughputs.TryGetValue("SRC", out double s) ? s : 0.0;
                Report(new VerificationProgress(
                    CurrentFile: activeVerificationFile,
                    ProcessedFiles: (int)pFiles,
                    TotalFiles: totalFiles,
                    ProcessedBytes: pBytes,
                    TotalBytes: totalBytes,
                    Phase: $"Verifying: {activeVerificationFile}",
                    CurrentFileBytes: 0,
                    CurrentFileProcessedBytes: 0,
                    MegaBytesPerSecond: Math.Round(totalMbPerSec, 1),
                    EstimatedTimeRemaining: etaTimeSpan,
                    IsPaused: false,
                    MultiDriveThroughputText: multiDriveThroughputText,
                    DeviceThroughputs: deviceThroughputs,
                    Stages: BuildVerificationStages(
                        totalFiles,
                        totalBytes,
                        pFiles,
                        pBytes,
                        Math.Round(totalMbPerSec, 1),
                        activeVerificationFile,
                        activeDestinations,
                        currentSnapshot,
                        deviceThroughputs,
                        driveDisplayNames,
                        scanDuplicates,
                        isCompleted: false),
                    SourceTelemetry: BuildSourceTelemetry(
                        sourcePath,
                        totalFiles,
                        totalBytes,
                        pBytes,
                        srcMbPerSec,
                        activeVerificationFile,
                        isCompleted: false,
                        isPaused: false),
                    DestinationTelemetries: BuildDestinationTelemetries(
                        activeDestinations,
                        destScanStats,
                        currentSnapshot,
                        deviceThroughputs,
                        driveDisplayNames,
                        totalFiles,
                        totalBytes,
                        pFiles,
                        pBytes,
                        isCompleted: false,
                        isPaused: false))
                {
                    Files = sourceFiles,
                    FinishedFiles = TakeUnreportedFiles()
                });
            }
        }, CancellationToken.None);

        try
        {
            // Decoupled pipeline degree of parallelism permits simultaneous cross-drive execution
            int maxParallelism = Math.Max(sourceConcurrency * 2, activeDestinations.Count * 4);

            await Parallel.ForEachAsync(
                sourceFiles.Select((file, index) => (file, index)),
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = maxParallelism,
                    CancellationToken = cancellationToken
                },
                async (pair, ct) =>
                {
                    (MediaFile sourceFile, int index) = pair;
                    ct.ThrowIfCancellationRequested();

                    if (pauseToken.IsPaused)
                    {
                        stopwatch.Stop();
                        hashingStopwatch.Stop();
                        await pauseToken.WaitWhilePausedAsync(ct).ConfigureAwait(false);
                        stopwatch.Start();
                        hashingStopwatch.Start();
                    }

                    VerificationResultItem result;
                    try
                    {
                        activeVerificationFile = sourceFile.RelativePath;

                        // Check if any active destination contains candidates matching source file length
                        bool hasAnyCandidate = activeDestinations.Any(d =>
                            destinationIndexes[d.Id].ContainsKey(sourceFile.FileLength));

                        Dictionary<string, FileMatchStatus> statuses = new();
                        MediaFile finalSourceFile = sourceFile;

                        if (nameAndSizeMatches is not null)
                        {
                            foreach (BackupDestination dest in activeDestinations)
                            {
                                statuses[dest.Id] = nameAndSizeMatches[dest.Id][index];
                            }
                        }
                        else if (!hasAnyCandidate)
                        {
                            // Fast-path: Missing on all destinations without performing any disk I/O on source card
                            foreach (BackupDestination dest in activeDestinations)
                            {
                                statuses[dest.Id] = new FileMatchStatus(
                                    DestinationId: dest.Id,
                                    DestinationRootPath: dest.RootPath,
                                    Status: MediaStatus.Missing,
                                    FailureReason: ContentAddressedMatcher.NO_MATCHING_SIZE_REASON);
                            }
                        }
                        else
                        {
                            // Ensure source file is hashed once under source media throttler
                            MediaFile hydratedSource;
                            await sourceThrottler.WaitAsync(ct).ConfigureAwait(false);
                            try
                            {
                                hydratedSource = await _matcher.EnsureHashesAsync(
                                    sourceFile,
                                    mode,
                                    inMemoryCache,
                                    persistenceChannel.Writer,
                                    onBytesRead: bytes => driveBytesRead.AddOrUpdate("SRC", bytes, (_, cur) => cur + bytes),
                                    cancellationToken: ct).ConfigureAwait(false);
                            }
                            finally
                            {
                                sourceThrottler.Release();
                            }

                            finalSourceFile = hydratedSource;

                            // Dispatch parallel candidate matches across all active destinations concurrently
                            Task<FileMatchStatus>[] matchTasks = activeDestinations.Select(async dest =>
                            {
                                Dictionary<long, List<MediaFile>> indexByLen = destinationIndexes[dest.Id];
                                SemaphoreSlim throttler = destinationThrottlers[dest.Id];

                                await throttler.WaitAsync(ct).ConfigureAwait(false);
                                try
                                {
                                    FileMatchStatus match = await _matcher.MatchFileAsync(
                                        hydratedSource,
                                        dest,
                                        indexByLen,
                                        mode,
                                        inMemoryCache,
                                        persistenceChannel.Writer,
                                        onSourceBytesRead: bytes => driveBytesRead.AddOrUpdate("SRC", bytes, (_, cur) => cur + bytes),
                                        onDestBytesRead: bytes => driveBytesRead.AddOrUpdate(dest.Id, bytes, (_, cur) => cur + bytes),
                                        cancellationToken: ct,
                                        unreadableFiles: unreadableFiles).ConfigureAwait(false);
                                    return ContentAddressedMatcher.WithDifferingFile(match, hydratedSource, indexByLen);
                                }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                                {
                                    AppLogger.Logger.Warning(
                                        ex,
                                        "Failed to check media file {FilePath} against {DestinationPath}",
                                        sourceFile.FullPath,
                                        dest.RootPath);
                                    return DescribeReadError(dest, ex);
                                }
                                finally
                                {
                                    throttler.Release();
                                }
                            }).ToArray();

                            FileMatchStatus[] resultsArray = await Task.WhenAll(matchTasks).ConfigureAwait(false);
                            for (int d = 0; d < activeDestinations.Count; d++)
                            {
                                statuses[activeDestinations[d].Id] = resultsArray[d];
                            }
                        }

                        if (inMemoryCache.TryGetValue(finalSourceFile.FullPath, out MediaFile? cachedSource))
                        {
                            finalSourceFile = finalSourceFile with
                            {
                                HeadHash = finalSourceFile.HeadHash ?? cachedSource.HeadHash,
                                TailHash = finalSourceFile.TailHash ?? cachedSource.TailHash,
                                DeepHash = finalSourceFile.DeepHash ?? cachedSource.DeepHash,
                                FullHash = finalSourceFile.FullHash ?? cachedSource.FullHash
                            };
                        }

                        result = new VerificationResultItem(finalSourceFile, statuses);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        AppLogger.Logger.Warning(
                            ex,
                            "Failed to verify media file {FilePath} due to an I/O error",
                            sourceFile.FullPath);

                        Dictionary<string, FileMatchStatus> errorStatuses = new();
                        foreach (BackupDestination dest in activeDestinations)
                        {
                            errorStatuses[dest.Id] = DescribeReadError(dest, ex);
                        }

                        result = new VerificationResultItem(sourceFile, errorStatuses);
                    }

                    resultArray[index] = result;
                    unreportedFiles.Enqueue(new FinishedFile(index, result));
                    Interlocked.Increment(ref processedFilesCount);
                    Interlocked.Add(ref processedBytesCount, sourceFile.FileLength);
                }).ConfigureAwait(false);
        }
        finally
        {
            reporterCts.Cancel();
            try
            {
                await progressReporterTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when canceling reporter
            }

            hashingStopwatch.Stop();

            // Drain and complete SQLite write-behind flusher
            persistenceChannel.Writer.TryComplete();
            flushWaitCts.Cancel();
            try
            {
                await persistenceTask.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppLogger.Logger.Warning(ex, "Background SQLite persistence flusher completed with an exception.");
            }

            sourceThrottler.Dispose();
            foreach (SemaphoreSlim throttler in destinationThrottlers.Values)
            {
                throttler.Dispose();
            }

            stopwatch.Stop();
        }

        int fullyVerifiedCount = 0;
        int partiallyVerifiedCount = 0;
        int missingCount = 0;
        int corruptCount = 0;

        foreach (VerificationResultItem item in resultArray)
        {
            if (item.HasAnyCorruption)
            {
                corruptCount++;
            }
            else if (item.IsFullyVerified)
            {
                fullyVerifiedCount++;
            }
            else if (item.IsPartiallyVerified)
            {
                partiallyVerifiedCount++;
            }
            else
            {
                missingCount++;
            }
        }

        List<VerificationResultItem> results = resultArray.ToList();

        OverallSafetyStatus overallStatus;
        if (totalFiles == 0)
        {
            overallStatus = OverallSafetyStatus.NoMediaFound;
        }
        else if (corruptCount > 0 || missingCount > 0 || unreadableFolders.Length > 0)
        {
            overallStatus = OverallSafetyStatus.UnsafeToFormat;
        }
        else if (partiallyVerifiedCount > 0)
        {
            overallStatus = OverallSafetyStatus.PartiallyBackedUp;
        }
        else if (fullyVerifiedCount == totalFiles && totalFiles > 0)
        {
            overallStatus = skippedFileTypes.Any(type => type.MayHoldMedia())
                ? OverallSafetyStatus.NotFullyChecked
                : OverallSafetyStatus.SafeToFormat;
        }
        else
        {
            overallStatus = OverallSafetyStatus.UnsafeToFormat;
        }

        DuplicateAnalysisResult? duplicateAnalysis = null;
        if (scanDuplicates && activeDestinations.Count > 0)
        {
            duplicateAnalysis = await _duplicateAnalyzer.AnalyzeDuplicatesAsync(
                sourceFiles,
                activeDestinations,
                allDestinationFiles,
                mode,
                progress,
                cancellationToken,
                pauseToken).ConfigureAwait(false);
        }

        VerificationSummary summary = new(
            TimestampUtc: startTimeUtc,
            SourcePath: sourcePath,
            Mode: mode,
            TotalFiles: totalFiles,
            TotalBytes: totalBytes,
            FullyVerifiedFiles: fullyVerifiedCount,
            PartiallyVerifiedFiles: partiallyVerifiedCount,
            MissingFiles: missingCount,
            CorruptFiles: corruptCount,
            SafetyStatus: overallStatus,
            Duration: stopwatch.Elapsed,
            DuplicateAnalysis: duplicateAnalysis)
        {
            UnreadableFolders = unreadableFolders,
            SkippedFileTypes = skippedFileTypes
        };

        // Results that a cancel kept from being reported must not come back as a completed run.
        cancellationToken.ThrowIfCancellationRequested();
        Report(DescribeWithoutSpeeds(
            "Verification Complete",
            currentFile: string.Empty,
            totalFiles,
            totalBytes,
            isCompleted: true));

        return (summary, results);

        void Report(VerificationProgress report)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                progress?.Report(report);
            }
        }

        List<FinishedFile> TakeUnreportedFiles()
        {
            List<FinishedFile> files = [];
            while (unreportedFiles.TryDequeue(out FinishedFile file))
            {
                files.Add(file);
            }

            return files;
        }

        VerificationProgress DescribeWithoutSpeeds(
            string phase,
            string currentFile,
            long doneFiles,
            long doneBytes,
            bool isPaused = false,
            bool isCompleted = false)
        {
            Dictionary<string, double> noSpeeds = new();
            return new VerificationProgress(
                CurrentFile: currentFile,
                ProcessedFiles: (int)doneFiles,
                TotalFiles: totalFiles,
                ProcessedBytes: doneBytes,
                TotalBytes: totalBytes,
                Phase: phase,
                IsPaused: isPaused,
                Stages: BuildVerificationStages(
                    totalFiles,
                    totalBytes,
                    doneFiles,
                    doneBytes,
                    0.0,
                    currentFile,
                    activeDestinations,
                    driveBytesRead,
                    noSpeeds,
                    driveDisplayNames,
                    scanDuplicates,
                    isCompleted),
                SourceTelemetry: BuildSourceTelemetry(
                    sourcePath,
                    totalFiles,
                    totalBytes,
                    doneBytes,
                    0.0,
                    currentFile,
                    isCompleted,
                    isPaused),
                DestinationTelemetries: BuildDestinationTelemetries(
                    activeDestinations,
                    destScanStats,
                    driveBytesRead,
                    noSpeeds,
                    driveDisplayNames,
                    totalFiles,
                    totalBytes,
                    doneFiles,
                    doneBytes,
                    isCompleted,
                    isPaused))
            {
                Files = sourceFiles
            };
        }
    }

    private static FileMatchStatus DescribeReadError(BackupDestination destination, Exception error) => new(
        DestinationId: destination.Id,
        DestinationRootPath: destination.RootPath,
        Status: MediaStatus.Corrupt,
        FailureReason: $"I/O Error: {error.Message}");

    private static IReadOnlyList<StageProgressInfo> BuildVerificationStages(
        int totalFiles,
        long totalBytes,
        long pFiles,
        long pBytes,
        double totalMbPerSec,
        string activeVerificationFile,
        IReadOnlyList<BackupDestination> activeDestinations,
        IReadOnlyDictionary<string, long> currentSnapshot,
        IReadOnlyDictionary<string, double> deviceThroughputs,
        IReadOnlyDictionary<string, string> driveDisplayNames,
        bool scanDuplicates,
        bool isCompleted = false)
    {
        double bytePct = isCompleted
            ? 100.0
            : (totalBytes > 0 ? Math.Min(100.0, (pBytes / (double)totalBytes) * 100.0) : 0.0);

        List<DestinationProgressInfo> destMeters = new(activeDestinations.Count);
        foreach (BackupDestination dest in activeDestinations)
        {
            long destBytes = currentSnapshot.TryGetValue(dest.Id, out long db) ? db : 0;
            string displayName = driveDisplayNames.TryGetValue(dest.Id, out string? dn) ? dn : dest.Name;
            double destMbPerSec = deviceThroughputs.TryGetValue(displayName, out double rate) ? rate : 0.0;
            double destPct = isCompleted
                ? 100.0
                : (totalBytes > 0 ? Math.Min(100.0, (pBytes / (double)totalBytes) * 100.0) : 0.0);

            destMeters.Add(new DestinationProgressInfo(
                DestinationId: dest.Id,
                DestinationName: displayName,
                ProcessedBytes: destBytes,
                TotalBytes: totalBytes,
                Percentage: destPct,
                MegaBytesPerSecond: isCompleted ? 0.0 : destMbPerSec,
                StatusText: isCompleted ? "Verified" : $"{destMbPerSec:F1} MB/s ({ByteSizeFormatter.Format(destBytes)} read)"));
        }

        StageStatus hashStatus = isCompleted || (pBytes >= totalBytes && totalBytes > 0)
            ? StageStatus.Completed
            : StageStatus.Running;

        StageStatus matchStatus = isCompleted || (pFiles >= totalFiles && totalFiles > 0)
            ? StageStatus.Completed
            : StageStatus.Running;

        List<StageProgressInfo> stages = new(4)
        {
            new(
                Id: PipelineStageId.Discovery,
                Title: "Media Discovery",
                Status: StageStatus.Completed,
                Percentage: 100.0,
                ProcessedUnits: totalFiles,
                TotalUnits: totalFiles,
                ProgressText: $"{totalFiles:N0} files found ({ByteSizeFormatter.Format(totalBytes)})",
                TelemetryText: "Complete"),
            new(
                Id: PipelineStageId.Hashing,
                Title: "Source Hashing",
                Status: hashStatus,
                Percentage: bytePct,
                ProcessedUnits: isCompleted ? totalBytes : pBytes,
                TotalUnits: totalBytes,
                ProgressText: isCompleted
                    ? $"{ByteSizeFormatter.Format(totalBytes)} ({totalFiles:N0} files)"
                    : $"{ByteSizeFormatter.Format(pBytes)} / {ByteSizeFormatter.Format(totalBytes)} ({pFiles:N0} / {totalFiles:N0} files)",
                TelemetryText: isCompleted ? "Complete" : $"{totalMbPerSec:F1} MB/s",
                ActiveFileName: isCompleted ? null : activeVerificationFile),
            new(
                Id: PipelineStageId.DestinationMatching,
                Title: "Destination Verification",
                Status: matchStatus,
                Percentage: bytePct,
                ProcessedUnits: isCompleted ? totalFiles : pFiles,
                TotalUnits: totalFiles,
                ProgressText: isCompleted
                    ? $"{totalFiles:N0} / {totalFiles:N0} files verified"
                    : $"{pFiles:N0} / {totalFiles:N0} files verified",
                TelemetryText: isCompleted ? "Complete" : $"{totalMbPerSec:F1} MB/s",
                DestinationMeters: destMeters)
        };

        if (scanDuplicates)
        {
            stages.Add(new StageProgressInfo(
                Id: PipelineStageId.DuplicateAnalysis,
                Title: "Duplicate Analysis",
                Status: isCompleted ? StageStatus.Completed : StageStatus.Pending,
                Percentage: isCompleted ? 100.0 : 0.0,
                ProcessedUnits: isCompleted ? totalFiles : 0,
                TotalUnits: totalFiles,
                ProgressText: isCompleted ? "Complete" : "Pending verification completion",
                TelemetryText: isCompleted ? "Complete" : "--"));
        }

        return stages;
    }

    private static SourceTelemetryInfo BuildSourceTelemetry(
        string sourcePath,
        int totalFiles,
        long totalBytes,
        long pBytes,
        double srcSpeedMbPerSec,
        string activeVerificationFile,
        bool isCompleted,
        bool isPaused)
    {
        double percentage = isCompleted
            ? 100.0
            : (totalBytes > 0 ? Math.Min(100.0, (pBytes / (double)totalBytes) * 100.0) : 0.0);

        string hashStatus = isPaused
            ? "PAUSED"
            : (isCompleted || (pBytes >= totalBytes && totalBytes > 0) ? "COMPLETE" : "HASHING");

        return new SourceTelemetryInfo(
            Path: sourcePath,
            ScanStatus: "COMPLETE",
            ScanFilesCount: totalFiles,
            ScanBytesCount: totalBytes,
            ScanSpeed: 0.0,
            IndexStatus: "INDEXED",
            HashStatus: hashStatus,
            Percentage: percentage,
            ProcessedBytes: isCompleted ? totalBytes : pBytes,
            TotalBytes: totalBytes,
            SpeedMbPerSec: isCompleted || isPaused ? 0.0 : srcSpeedMbPerSec,
            CurrentFile: isCompleted ? null : activeVerificationFile);
    }

    private static IReadOnlyList<DestinationTelemetryInfo> BuildDestinationTelemetries(
        IReadOnlyList<BackupDestination> activeDestinations,
        IReadOnlyDictionary<string, (int Count, long Bytes)> destScanStats,
        IReadOnlyDictionary<string, long> currentSnapshot,
        IReadOnlyDictionary<string, double> deviceThroughputs,
        IReadOnlyDictionary<string, string> driveDisplayNames,
        int totalFiles,
        long totalBytes,
        long pFiles,
        long pBytes,
        bool isCompleted,
        bool isPaused)
    {
        double percentage = isCompleted
            ? 100.0
            : (totalBytes > 0 ? Math.Min(100.0, (pBytes / (double)totalBytes) * 100.0) : 0.0);

        List<DestinationTelemetryInfo> destTelemetries = new(activeDestinations.Count);
        foreach (BackupDestination dest in activeDestinations)
        {
            string displayName = driveDisplayNames.TryGetValue(dest.Id, out string? dn) ? dn : dest.Name;
            double dSpeed = deviceThroughputs.TryGetValue(displayName, out double rate) ? rate : 0.0;
            long dBytes = currentSnapshot.TryGetValue(dest.Id, out long db) ? db : 0;
            int scanFiles = destScanStats.TryGetValue(dest.Id, out (int Count, long Bytes) stats) ? stats.Count : 0;
            long scanBytes = stats.Bytes;

            string verifyStatus = isPaused
                ? "PAUSED"
                : (isCompleted || (pFiles >= totalFiles && totalFiles > 0) ? "VERIFIED" : "VERIFYING");

            string statusText = isCompleted
                ? "Verified"
                : (isPaused ? "Paused" : $"{dSpeed:F1} MB/s ({ByteSizeFormatter.Format(dBytes)} read)");

            destTelemetries.Add(new DestinationTelemetryInfo(
                DestinationId: dest.Id,
                DestinationName: displayName,
                RootPath: dest.RootPath,
                ScanStatus: "COMPLETE",
                ScanFilesCount: scanFiles,
                ScanBytesCount: scanBytes,
                ScanSpeed: 0.0,
                IndexStatus: "INDEXED",
                VerifyStatus: verifyStatus,
                Percentage: percentage,
                VerifiedFiles: isCompleted ? totalFiles : (int)pFiles,
                TotalFiles: totalFiles,
                BytesRead: dBytes,
                SpeedMbPerSec: isCompleted || isPaused ? 0.0 : dSpeed,
                StatusText: statusText));
        }

        return destTelemetries;
    }
}
