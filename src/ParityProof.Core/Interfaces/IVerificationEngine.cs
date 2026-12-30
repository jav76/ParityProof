using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;

namespace ParityProof.Core.Interfaces;

public interface IVerificationEngine
{
    /// <param name="progress">
    /// The first report comes from the calling thread, all others can come from background threads. Between the scan and
    /// the duplicate scan, calls come one at a time:
    /// <list type="number">
    /// <item>
    /// One report with <see cref="VerificationProgress.Files"/>, before any result. A card without files has none.
    /// </item>
    /// <item>
    /// Reports with <see cref="VerificationProgress.FinishedFiles"/>, also while paused. In a run that completes, each
    /// file is in exactly one of them. All are sent before the duplicate scan starts and before this method returns. A
    /// result never changes after it was reported.
    /// </item>
    /// </list>
    /// <para>
    /// After a cancel, results are no longer reported, also not those of files that were still being checked. Only a
    /// report that is being sent at that moment can still arrive.
    /// </para>
    /// <para>
    /// <see cref="Progress{T}"/> passes reports on later: after a cancel, after this method has returned, or out of
    /// order if there is no synchronization context. So place results by their index, and ignore reports of a run that
    /// was cancelled or has ended.
    /// </para>
    /// <para>
    /// Reported results are not a verdict. Only the returned summary says whether the card is safe to format.
    /// </para>
    /// </param>
    /// <exception cref="OperationCanceledException">
    /// A cancel was requested before everything was reported, even if all files were already checked.
    /// </exception>
    Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
        string sourcePath,
        IReadOnlyList<BackupDestination> destinations,
        VerificationMode mode,
        FilterPreset filterPreset,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        bool scanDuplicates = false);
}
