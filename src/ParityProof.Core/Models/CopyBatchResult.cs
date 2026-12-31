using System;
using System.Collections.Generic;
using System.IO;

namespace ParityProof.Core.Models;

public sealed record CopyFailure(
    string RelativePath,
    string SourcePath,
    string DestinationRootPath,
    string ErrorMessage);

/// <summary>
/// A file on a backup that has the name and size of the card file but other content. It is damaged, or another photo
/// with the same name, so it was kept, and the copy got another name.
/// </summary>
public sealed record KeptFile(
    string RelativePath,
    string DestinationRootPath,
    string CopyPath)
{
    public string CopyName => Path.GetFileName(CopyPath);
}

// Counts are per source file: failed when any destination did not receive the file, skipped when every
// destination already held an identical copy, copied otherwise. Failures has one entry per file and destination.
public sealed record CopyBatchResult(
    int CopiedCount,
    int SkippedCount,
    int FailedFileCount,
    int RenamedCopyCount,
    IReadOnlyList<CopyFailure> Failures)
{
    public IReadOnlyList<KeptFile> KeptFiles { get; init; } = [];

    public static CopyBatchResult Empty { get; } = new(
        0,
        0,
        0,
        0,
        Array.Empty<CopyFailure>());
}
