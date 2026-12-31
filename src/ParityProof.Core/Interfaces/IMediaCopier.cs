using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;

namespace ParityProof.Core.Interfaces;

public interface IMediaCopier
{
    Task<CopyBatchResult> CopyMissingFilesAsync(
        IReadOnlyList<MediaFile> missingFiles,
        string destinationRootPath,
        IProgress<CopyProgressInfo>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        CheckFindings? findings = null);

    /// <summary>
    /// Copies the files to every backup that has no good copy of them. A file on a backup is never replaced: if its name
    /// is taken, the copy gets the next free one.
    /// </summary>
    /// <param name="findings">
    /// What the check found out. A file it called corrupt is copied, and the new copy is read back completely after a
    /// Deep Probe or Full check. Without findings, a file counts as present if its size, start and end match.
    /// </param>
    Task<CopyBatchResult> CopyMissingFilesAsync(
        IReadOnlyList<MediaFile> missingFiles,
        IReadOnlyList<string> destinationRootPaths,
        IProgress<CopyProgressInfo>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        CheckFindings? findings = null);
}
