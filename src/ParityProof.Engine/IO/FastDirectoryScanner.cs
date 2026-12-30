using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
using ParityProof.Core.Utils;
using ParityProof.Platform.Diagnostics;

namespace ParityProof.Engine.IO;

public static class FastDirectoryScanner
{
    private const int PROGRESS_REPORT_INTERVAL_MS = 50;


    private static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cr2", ".cr3", ".nef", ".arw", ".raf", ".dng", ".rw2", ".orf", ".iiq", ".3fr"
    };

    private static readonly HashSet<string> StandardImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".heic", ".heif", ".tif", ".tiff", ".png", ".webp"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mov", ".mp4", ".mxf", ".braw", ".r3d", ".avi", ".mts"
    };

    private static readonly HashSet<string> SidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xmp", ".thm", ".lrv"
    };

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "$recycle.bin", "system volume information", ".trashes", ".fseventsd",
        ".spotlight-v100", ".git", ".github", "node_modules", ".cache",
        "#recycle", "@eadir", "appdata", ".thumbnails", ".trash", "__pycache__",
        ".zfs", "#snapshot", ".snapshots", ".recycle", "@recycle",
        ".temporaryitems", ".documentrevisions-v100"
    };

    // Folders of the operating system or NAS that normal users may not open, and that cameras never create.
    private static readonly HashSet<string> ProtectedSystemDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "lost+found", "WindowsImageBackup", "WindowsApps", "WpSystem", "WUDownloadCache", "@Recently-Snapshot",
        "Backups.backupdb"
    };

    private static readonly string[] IgnoredDirectorySuffixes =
    {
        ".lrdata",
        ".photoslibrary",
        ".photolibrary",
        ".aplibrary",
        ".copkg"
    };

    public static bool IsIgnoredDirectory(string dirName)
    {
        if (string.IsNullOrWhiteSpace(dirName))
        {
            return true;
        }

        return IsIgnoredDirectory(dirName.AsSpan());
    }

    public static bool IsIgnoredDirectory(ReadOnlySpan<char> dirName)
    {
        if (dirName.IsEmpty || dirName.IsWhiteSpace())
        {
            return true;
        }

        if (dirName.StartsWith(".trash-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string suffix in IgnoredDirectorySuffixes)
        {
            if (dirName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return IgnoredDirectories.GetAlternateLookup<ReadOnlySpan<char>>().Contains(dirName);
    }

    public static MediaCategory CategorizeExtension(string extension)
    {
        if (RawExtensions.Contains(extension))
        {
            return MediaCategory.PhotoRaw;
        }

        if (StandardImageExtensions.Contains(extension))
        {
            return MediaCategory.PhotoStandard;
        }

        if (VideoExtensions.Contains(extension))
        {
            return MediaCategory.Video;
        }

        if (SidecarExtensions.Contains(extension))
        {
            return MediaCategory.Sidecar;
        }

        return MediaCategory.Other;
    }

    [LogMethod]
    public static IReadOnlyList<MediaFile> ScanDirectory(
        string rootPath,
        FilterPreset preset,
        CancellationToken cancellationToken = default)
    {
        return ScanDirectoryAsync(
            rootPath,
            preset,
            cancellationToken: cancellationToken).GetAwaiter().GetResult();
    }

    /// <param name="excludedDirectory">
    /// A folder whose files are left out, also when it is reached through another path. Backups are scanned without
    /// the card, because a card inside a backup folder would otherwise count as its own backup.
    /// </param>
    /// <param name="onUnreadableDirectory">
    /// Called with the relative path of each folder that could not be read completely ("." for the root), possibly
    /// from several threads at once. Files in such a folder can be absent from the result.
    /// </param>
    [LogMethod]
    public static async Task<IReadOnlyList<MediaFile>> ScanDirectoryAsync(
        string rootPath,
        FilterPreset preset,
        string phaseName = "Scanning Directory",
        int referenceTotalFiles = 0,
        long referenceTotalBytes = 0,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        string? destinationId = null,
        string? destinationName = null,
        string? excludedDirectory = null,
        Action<string>? onUnreadableDirectory = null)
    {
        List<MediaFile> emptyList = new();
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return emptyList;
        }

        string normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));

        ConcurrentDictionary<string, byte> visitedDirectories = new(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        visitedDirectories.TryAdd(normalizedRoot, 0);

        if (!string.IsNullOrWhiteSpace(excludedDirectory))
        {
            string realRoot = RealPath.Resolve(rootPath);
            string realExcluded = RealPath.Resolve(excludedDirectory);
            if (RealPath.IsSameOrInside(realRoot, realExcluded))
            {
                return emptyList;
            }

            if (RealPath.IsSameOrInside(realExcluded, realRoot))
            {
                string excludedSubDir = Path.GetRelativePath(realRoot, realExcluded);
                visitedDirectories.TryAdd(Path.Combine(normalizedRoot, excludedSubDir), 0);
            }
        }

        int workerCount = StorageMediaDetector.GetRecommendedWorkerCount(rootPath);
        Channel<string> dirQueue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = false
        });

        ConcurrentBag<MediaFile> discoveredFiles = new();
        long totalDiscoveredFiles = 0;
        long totalDiscoveredBytes = 0;
        int pendingDirectoryTasks = 1;
        string currentActiveFolder = string.Empty;

        Stopwatch scanStopwatch = Stopwatch.StartNew();
        CancellationTokenSource reporterCts = new();

        dirQueue.Writer.TryWrite(normalizedRoot);

        Task progressReporterTask = Task.Run(async () =>
        {
            while (!reporterCts.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(PROGRESS_REPORT_INTERVAL_MS, reporterCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (pauseToken.IsPaused)
                {
                    long pFilesPaused = Interlocked.Read(ref totalDiscoveredFiles);
                    long pBytesPaused = Interlocked.Read(ref totalDiscoveredBytes);

                    SourceTelemetryInfo? pauseSrc = destinationId is null
                        ? new(
                            Path: normalizedRoot,
                            ScanStatus: "PAUSED",
                            ScanFilesCount: (int)pFilesPaused,
                            ScanBytesCount: pBytesPaused,
                            ScanSpeed: 0,
                            IndexStatus: "PENDING",
                            HashStatus: "PENDING",
                            Percentage: 0.0,
                            ProcessedBytes: 0,
                            TotalBytes: pBytesPaused,
                            SpeedMbPerSec: 0,
                            CurrentFile: currentActiveFolder)
                        : null;

                    DestinationTelemetryInfo[]? pauseDest = destinationId is not null
                        ? new DestinationTelemetryInfo[]
                        {
                            new(
                                DestinationId: destinationId,
                                DestinationName: destinationName ?? destinationId,
                                RootPath: normalizedRoot,
                                ScanStatus: "PAUSED",
                                ScanFilesCount: (int)pFilesPaused,
                                ScanBytesCount: pBytesPaused,
                                ScanSpeed: 0,
                                IndexStatus: "PENDING",
                                VerifyStatus: "PENDING",
                                Percentage: 0.0,
                                VerifiedFiles: 0,
                                TotalFiles: 0,
                                BytesRead: pBytesPaused,
                                SpeedMbPerSec: 0,
                                StatusText: "Paused")
                        }
                        : null;

                    progress?.Report(new VerificationProgress(
                        CurrentFile: currentActiveFolder,
                        ProcessedFiles: (int)pFilesPaused,
                        TotalFiles: referenceTotalFiles,
                        ProcessedBytes: pBytesPaused,
                        TotalBytes: referenceTotalBytes,
                        Phase: $"{phaseName} (Paused)",
                        CurrentFileBytes: 0,
                        CurrentFileProcessedBytes: 0,
                        MegaBytesPerSecond: 0,
                        EstimatedTimeRemaining: TimeSpan.Zero,
                        IsPaused: true,
                        ScanRateFilesPerSecond: 0,
                        Stages: CreateScanStages(pFilesPaused, pBytesPaused, 0, isCompleted: false),
                        SourceTelemetry: pauseSrc,
                        DestinationTelemetries: pauseDest));
                    continue;
                }

                double elapsedSeconds = scanStopwatch.Elapsed.TotalSeconds;
                long filesCount = Interlocked.Read(ref totalDiscoveredFiles);
                long bytesCount = Interlocked.Read(ref totalDiscoveredBytes);
                double scanRate = elapsedSeconds > 0 ? (filesCount / elapsedSeconds) : 0.0;
                double mbDiscovered = bytesCount / (1024.0 * 1024.0);
                double mbPerSec = elapsedSeconds > 0 ? (mbDiscovered / elapsedSeconds) : 0.0;

                SourceTelemetryInfo? liveSrc = destinationId is null
                    ? new(
                        Path: normalizedRoot,
                        ScanStatus: "SCANNING",
                        ScanFilesCount: (int)filesCount,
                        ScanBytesCount: bytesCount,
                        ScanSpeed: Math.Round(scanRate, 0),
                        IndexStatus: "PENDING",
                        HashStatus: "PENDING",
                        Percentage: 0.0,
                        ProcessedBytes: 0,
                        TotalBytes: bytesCount,
                        SpeedMbPerSec: Math.Round(mbPerSec, 1),
                        CurrentFile: currentActiveFolder)
                    : null;

                DestinationTelemetryInfo[]? liveDest = destinationId is not null
                    ? new DestinationTelemetryInfo[]
                    {
                        new(
                            DestinationId: destinationId,
                            DestinationName: destinationName ?? destinationId,
                            RootPath: normalizedRoot,
                            ScanStatus: "SCANNING",
                            ScanFilesCount: (int)filesCount,
                            ScanBytesCount: bytesCount,
                            ScanSpeed: Math.Round(scanRate, 0),
                            IndexStatus: "PENDING",
                            VerifyStatus: "PENDING",
                            Percentage: 0.0,
                            VerifiedFiles: 0,
                            TotalFiles: 0,
                            BytesRead: bytesCount,
                            SpeedMbPerSec: Math.Round(mbPerSec, 1),
                            StatusText: $"Scanning ({Math.Round(mbPerSec, 1):F1} MB/s)")
                    }
                    : null;

                progress?.Report(new VerificationProgress(
                    CurrentFile: currentActiveFolder,
                    ProcessedFiles: (int)filesCount,
                    TotalFiles: referenceTotalFiles,
                    ProcessedBytes: bytesCount,
                    TotalBytes: referenceTotalBytes,
                    Phase: $"{phaseName} ({filesCount:N0} files found)",
                    CurrentFileBytes: 0,
                    CurrentFileProcessedBytes: 0,
                    MegaBytesPerSecond: Math.Round(mbPerSec, 1),
                    EstimatedTimeRemaining: TimeSpan.Zero,
                    IsPaused: false,
                    ScanRateFilesPerSecond: Math.Round(scanRate, 0),
                    Stages: CreateScanStages(filesCount, bytesCount, scanRate, isCompleted: false),
                    SourceTelemetry: liveSrc,
                    DestinationTelemetries: liveDest));
            }
        }, CancellationToken.None);


        EnumerationOptions enumOptions = new()
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.System | FileAttributes.Hidden,
            MatchCasing = MatchCasing.CaseInsensitive
        };

        Task[] workerTasks = new Task[workerCount];
        for (int i = 0; i < workerCount; i++)
        {
            workerTasks[i] = Task.Run(async () =>
            {
                ChannelReader<string> reader = dirQueue.Reader;
                while (await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (reader.TryRead(out string? currentDir))
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (pauseToken.IsPaused)
                        {
                            scanStopwatch.Stop();
                            await pauseToken.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
                            scanStopwatch.Start();
                        }

                        string relativeDir = Path.GetRelativePath(normalizedRoot, currentDir);
                        bool isRootDir = string.IsNullOrEmpty(relativeDir) || relativeDir == ".";
                        string normalizedRelativeDir = isRootDir ? string.Empty : relativeDir.Replace('\\', '/');
                        currentActiveFolder = isRootDir ? currentDir : normalizedRelativeDir;

                        List<string> subDirectoriesToEnqueue = new();
                        Exception? readError = null;
                        try
                        {
                            FileSystemEnumerable<bool> fileSystemEnumerable = new(
                                currentDir,
                                (ref FileSystemEntry entry) =>
                                {
                                    if (entry.IsDirectory)
                                    {
                                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                                        {
                                            return false;
                                        }

                                        if (!IsIgnoredDirectory(entry.FileName))
                                        {
                                            string subDirPath = entry.ToFullPath();
                                            string canonicalSubDir = Path.GetFullPath(subDirPath).TrimEnd(
                                                Path.DirectorySeparatorChar,
                                                Path.AltDirectorySeparatorChar);

                                            if (visitedDirectories.TryAdd(canonicalSubDir, 0))
                                            {
                                                subDirectoriesToEnqueue.Add(subDirPath);
                                            }
                                        }
                                        return false;
                                    }

                                    long fileLength = entry.Length;
                                    DateTime lastWriteTimeUtc = entry.LastWriteTimeUtc.UtcDateTime;
                                    if (fileLength == 0)
                                    {
                                        // Linux and macOS list a file or folder that cannot be looked up as an empty
                                        // file instead of raising an error, so empty files are looked up again.
                                        try
                                        {
                                            FileInfo file = new(entry.ToFullPath());
                                            fileLength = file.Length;
                                            lastWriteTimeUtc = file.LastWriteTimeUtc;
                                        }
                                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                                        {
                                            readError = ex;
                                            return false;
                                        }
                                    }

                                    ReadOnlySpan<char> fileNameSpan = entry.FileName;
                                    int dotIndex = fileNameSpan.LastIndexOf('.');
                                    if (dotIndex < 0)
                                    {
                                        return false;
                                    }

                                    ReadOnlySpan<char> extSpan = fileNameSpan[dotIndex..];
                                    if (!MatchesExtensionSpan(extSpan, preset.Extensions) &&
                                        (!preset.IncludeSidecars || !MatchesExtensionSpan(extSpan, SidecarExtensions)))
                                    {
                                        return false;
                                    }

                                    string fileName = entry.FileName.ToString();
                                    string fullPath = Path.Combine(currentDir, fileName);
                                    string relativePath = isRootDir ? fileName : $"{normalizedRelativeDir}/{fileName}";
                                    string extString = extSpan.ToString();
                                    MediaCategory category = CategorizeExtension(extString);

                                    MediaFile mediaFile = new(
                                        RelativePath: relativePath,
                                        FullPath: fullPath,
                                        FileLength: fileLength,
                                        LastWriteTimeUtc: lastWriteTimeUtc,
                                        Category: category);

                                    discoveredFiles.Add(mediaFile);
                                    Interlocked.Increment(ref totalDiscoveredFiles);
                                    Interlocked.Add(ref totalDiscoveredBytes, fileLength);

                                    return true;
                                },
                                enumOptions);

                            foreach (bool isMatch in fileSystemEnumerable)
                            {
                                cancellationToken.ThrowIfCancellationRequested();

                                if (isMatch)
                                {
                                    long currentTotal = Interlocked.Read(ref totalDiscoveredFiles);
                                    if (currentTotal <= 5)
                                    {
                                        double elapsed = scanStopwatch.Elapsed.TotalSeconds;
                                        double scanRate = elapsed > 0 ? (currentTotal / elapsed) : 0.0;
                                        double mbDiscovered = Interlocked.Read(ref totalDiscoveredBytes) / (1024.0 * 1024.0);
                                        double mbPerSec = elapsed > 0 ? (mbDiscovered / elapsed) : 0.0;

                                        long currentBytes = Interlocked.Read(ref totalDiscoveredBytes);
                                        progress?.Report(new VerificationProgress(
                                            CurrentFile: currentActiveFolder,
                                            ProcessedFiles: (int)currentTotal,
                                            TotalFiles: referenceTotalFiles,
                                            ProcessedBytes: currentBytes,
                                            TotalBytes: referenceTotalBytes,
                                            Phase: $"{phaseName} ({currentTotal:N0} files found)",
                                            CurrentFileBytes: 0,
                                            CurrentFileProcessedBytes: 0,
                                            MegaBytesPerSecond: Math.Round(mbPerSec, 1),
                                            EstimatedTimeRemaining: TimeSpan.Zero,
                                            IsPaused: false,
                                            ScanRateFilesPerSecond: Math.Round(scanRate, 0),
                                            Stages: CreateScanStages(currentTotal, currentBytes, scanRate, isCompleted: false)));
                                    }
                                }

                                if (pauseToken.IsPaused)
                                {
                                    scanStopwatch.Stop();
                                    long currentTotal = Interlocked.Read(ref totalDiscoveredFiles);
                                    long currentBytes = Interlocked.Read(ref totalDiscoveredBytes);
                                    progress?.Report(new VerificationProgress(
                                        CurrentFile: currentActiveFolder,
                                        ProcessedFiles: (int)currentTotal,
                                        TotalFiles: referenceTotalFiles,
                                        ProcessedBytes: currentBytes,
                                        TotalBytes: referenceTotalBytes,
                                        Phase: $"{phaseName} (Paused)",
                                        CurrentFileBytes: 0,
                                        CurrentFileProcessedBytes: 0,
                                        MegaBytesPerSecond: 0,
                                        EstimatedTimeRemaining: TimeSpan.Zero,
                                        IsPaused: true,
                                        ScanRateFilesPerSecond: 0,
                                        Stages: CreateScanStages(currentTotal, currentBytes, 0, isCompleted: false)));

                                    await pauseToken.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
                                    scanStopwatch.Start();
                                }
                            }
                        }
                        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                        {
                            readError = ex;
                        }

                        // Linux ends the listing without an error if the folder disappears while it is read.
                        if (readError is null && !Directory.Exists(currentDir))
                        {
                            readError = new DirectoryNotFoundException($"The folder '{currentDir}' disappeared.");
                        }

                        if (readError is not null)
                        {
                            AppLogger.Logger.Warning(readError, "Could not read all of folder {FolderPath}", currentDir);
                        }

                        bool isProtectedSystemFolder = readError is UnauthorizedAccessException && !isRootDir &&
                            ProtectedSystemDirectories.Contains(Path.GetFileName(currentDir));
                        if (readError is not null && !isProtectedSystemFolder)
                        {
                            onUnreadableDirectory?.Invoke(isRootDir ? "." : normalizedRelativeDir);
                        }

                        if (subDirectoriesToEnqueue.Count > 0)
                        {
                            Interlocked.Add(ref pendingDirectoryTasks, subDirectoriesToEnqueue.Count);
                            foreach (string subDir in subDirectoriesToEnqueue)
                            {
                                dirQueue.Writer.TryWrite(subDir);
                            }
                        }

                        if (Interlocked.Decrement(ref pendingDirectoryTasks) == 0)
                        {
                            dirQueue.Writer.TryComplete();
                        }
                    }
                }
            }, cancellationToken);
        }

        try
        {
            await Task.WhenAll(workerTasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            dirQueue.Writer.TryComplete();
            throw;
        }
        finally
        {
            reporterCts.Cancel();
            await progressReporterTask.ConfigureAwait(false);
            scanStopwatch.Stop();
        }

        List<MediaFile> finalResults = discoveredFiles.ToList();
        finalResults.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
        double totalSeconds = scanStopwatch.Elapsed.TotalSeconds;
        double finalRate = totalSeconds > 0 ? (finalResults.Count / totalSeconds) : 0.0;
        double finalMb = totalDiscoveredBytes / (1024.0 * 1024.0);
        double finalMbPerSec = totalSeconds > 0 ? (finalMb / totalSeconds) : 0.0;

        progress?.Report(new VerificationProgress(
            CurrentFile: string.Empty,
            ProcessedFiles: finalResults.Count,
            TotalFiles: referenceTotalFiles,
            ProcessedBytes: totalDiscoveredBytes,
            TotalBytes: referenceTotalBytes,
            Phase: $"{phaseName} Complete ({finalResults.Count:N0} files found)",
            CurrentFileBytes: 0,
            CurrentFileProcessedBytes: 0,
            MegaBytesPerSecond: Math.Round(finalMbPerSec, 1),
            EstimatedTimeRemaining: TimeSpan.Zero,
            IsPaused: false,
            ScanRateFilesPerSecond: Math.Round(finalRate, 0),
            Stages: CreateScanStages(finalResults.Count, totalDiscoveredBytes, finalRate, isCompleted: true)));

        return finalResults;
    }

    private static IReadOnlyList<StageProgressInfo> CreateScanStages(
        long filesCount,
        long bytesCount,
        double scanRate,
        bool isCompleted = false)
    {
        return new StageProgressInfo[]
        {
            new(
                Id: PipelineStageId.Discovery,
                Title: "Media Discovery",
                Status: isCompleted ? StageStatus.Completed : StageStatus.Running,
                Percentage: isCompleted ? 100.0 : 0.0,
                ProcessedUnits: filesCount,
                TotalUnits: isCompleted ? filesCount : 0,
                ProgressText: $"{filesCount:N0} files found ({ByteSizeFormatter.Format(bytesCount)})",
                TelemetryText: isCompleted ? "Complete" : $"{scanRate:N0} files/s",
                IsIndeterminate: !isCompleted),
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
        };
    }

    private static bool MatchesExtensionSpan(ReadOnlySpan<char> targetSpan, IReadOnlySet<string> allowedExtensions)
    {
        foreach (string allowed in allowedExtensions)
        {
            if (targetSpan.Equals(allowed.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
