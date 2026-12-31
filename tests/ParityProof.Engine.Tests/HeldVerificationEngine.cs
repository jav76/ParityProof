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

namespace ParityProof.Engine.Tests;

/// <summary>
/// Reports and finishes only what a test tells it to. The card has one file per status, with that status on every backup.
/// </summary>
internal sealed class HeldVerificationEngine(params MediaStatus[] statuses) : IVerificationEngine
{
    private readonly List<HeldRun> _runs = [];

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
        VerificationResultItem[] results = statuses
            .Select((status, index) => CreateResult(sourcePath, $"DCIM/IMG_{index + 1:00000}.JPG", destinations, status))
            .ToArray();
        HeldRun run = new(results, progress!);
        run.Report();
        lock (_runs)
        {
            _runs.Add(run);
        }

        await run.Finished.WaitAsync(cancellationToken).ConfigureAwait(false);
        int verified = results.Count(item => item.IsFullyVerified);
        int corrupt = results.Count(item => item.HasAnyCorruption);
        return (
            new VerificationSummary(
                TimestampUtc: DateTime.UtcNow,
                SourcePath: sourcePath,
                Mode: mode,
                TotalFiles: results.Length,
                TotalBytes: results.Length,
                FullyVerifiedFiles: verified,
                PartiallyVerifiedFiles: 0,
                MissingFiles: results.Length - verified - corrupt,
                CorruptFiles: corrupt,
                SafetyStatus: verified == results.Length
                    ? OverallSafetyStatus.SafeToFormat
                    : OverallSafetyStatus.UnsafeToFormat,
                Duration: TimeSpan.FromSeconds(1)),
            results);
    }

    /// <summary>
    /// Waits until a run has reported the files on the card. The first one is number 1.
    /// </summary>
    public async Task<HeldRun> WaitForRunAsync(int number)
    {
        while (true)
        {
            lock (_runs)
            {
                if (_runs.Count >= number)
                {
                    return _runs[number - 1];
                }
            }

            await Task.Delay(5);
        }
    }

    public static VerificationResultItem CreateResult(
        string cardPath,
        string relativePath,
        IReadOnlyList<BackupDestination> backups,
        MediaStatus status) => new(
        new MediaFile(relativePath, Path.Combine(cardPath, relativePath), 1, default, MediaCategory.PhotoStandard),
        backups.ToDictionary(backup => backup.Id, backup => new FileMatchStatus(backup.Id, backup.RootPath, status)));
}

internal sealed class HeldRun(IReadOnlyList<VerificationResultItem> results, IProgress<VerificationProgress> progress)
{
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly MediaFile[] _files = results.Select(result => result.SourceFile).ToArray();
    private int _doneCount;

    public Task Finished => _finished.Task;

    /// <summary>
    /// Reports these files as finished. The first one is number 0.
    /// </summary>
    public void Report(params int[] fileIndexes)
    {
        _doneCount += fileIndexes.Length;
        progress.Report(new VerificationProgress(string.Empty, _doneCount, _files.Length, _doneCount, _files.Length, string.Empty)
        {
            Files = _files,
            FinishedFiles = fileIndexes.Select(index => new FinishedFile(index, results[index])).ToList()
        });
    }

    public void Finish() => _finished.TrySetResult();

    public void Fail() => _finished.TrySetException(new IOException("The card was removed"));
}
