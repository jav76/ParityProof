using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;

namespace ParityProof.App.Tests;

/// <summary>
/// Finishes at once with the given result, or keeps running until it is cancelled or told to finish.
/// </summary>
internal sealed class ScriptedDuplicateAnalyzer : IDuplicateAnalyzer
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool KeepRunning { get; set; }

    public DuplicateAnalysisResult Result { get; set; } = DuplicateAnalysisResult.Empty;

    public Task Entered => _entered.Task;

    public void Finish() => _finish.SetResult();

    public async Task<DuplicateAnalysisResult> AnalyzeDuplicatesAsync(
        IReadOnlyList<MediaFile> sourceFiles,
        IReadOnlyList<BackupDestination> destinations,
        IReadOnlyDictionary<string, IReadOnlyList<MediaFile>> destinationFiles,
        VerificationMode mode,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default)
    {
        _entered.TrySetResult();
        if (KeepRunning)
        {
            await _finish.Task.WaitAsync(cancellationToken);
        }

        return Result;
    }
}
