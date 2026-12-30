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
using ParityProof.Engine.IO;

namespace ParityProof.Engine.Matching;

public sealed record DuplicateScanResult(
    bool HasSourceMedia,
    DuplicateAnalysisResult Analysis,
    int CheckedBackupCount);

/// <summary>
/// Scans a card and its backups, then finds the duplicates among them, without verifying anything.
/// </summary>
public sealed class DuplicateScan
{
    private readonly IDuplicateAnalyzer _analyzer;

    public DuplicateScan(IDuplicateAnalyzer analyzer)
    {
        _analyzer = analyzer;
    }

    public async Task<DuplicateScanResult> RunAsync(
        string sourcePath,
        IReadOnlyList<BackupDestination> destinations,
        VerificationMode mode,
        FilterPreset filterPreset,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<MediaFile> sourceFiles = await FastDirectoryScanner.ScanDirectoryAsync(
            sourcePath,
            filterPreset,
            phaseName: "Scanning Source Directory...",
            progress: progress,
            cancellationToken: cancellationToken,
            pauseToken: pauseToken).ConfigureAwait(false);

        if (sourceFiles.Count == 0)
        {
            return new DuplicateScanResult(
                HasSourceMedia: false,
                DuplicateAnalysisResult.Empty,
                CountConnectedBackups(destinations));
        }

        Task<(string Id, IReadOnlyList<MediaFile> Files)>[] destinationScans = destinations
            .Select(async destination =>
            {
                IReadOnlyList<MediaFile> files = await FastDirectoryScanner.ScanDirectoryAsync(
                    destination.RootPath,
                    filterPreset,
                    phaseName: $"Indexing: {destination.Name}",
                    progress: progress,
                    cancellationToken: cancellationToken,
                    pauseToken: pauseToken,
                    destinationId: destination.Id,
                    destinationName: destination.Name,
                    excludedDirectory: sourcePath).ConfigureAwait(false);
                return (destination.Id, files);
            })
            .ToArray();

        Dictionary<string, IReadOnlyList<MediaFile>> destinationFiles = new();
        foreach ((string id, IReadOnlyList<MediaFile> files) in await Task.WhenAll(destinationScans).ConfigureAwait(false))
        {
            destinationFiles[id] = files;
        }

        DuplicateAnalysisResult analysis = await _analyzer.AnalyzeDuplicatesAsync(
            sourceFiles,
            destinations,
            destinationFiles,
            mode,
            progress,
            cancellationToken,
            pauseToken).ConfigureAwait(false);

        return new DuplicateScanResult(HasSourceMedia: true, analysis, CountConnectedBackups(destinations));
    }

    // The scanner returns an empty list for a missing folder, so an unplugged backup looks like a clean one.
    public static int CountConnectedBackups(IReadOnlyList<BackupDestination> destinations) =>
        destinations.Count(destination => Directory.Exists(destination.RootPath));
}
