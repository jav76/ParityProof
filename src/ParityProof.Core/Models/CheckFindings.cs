using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;

namespace ParityProof.Core.Models;

/// <summary>
/// What the last check found out about the files to copy. Without it, a copy can only compare the start and the end of
/// a file, and would take one that is damaged in the middle for a good one.
/// </summary>
public sealed class CheckFindings
{
    private readonly Dictionary<string, VerificationResultItem> _resultsBySourcePath;

    public CheckFindings(VerificationMode mode, IEnumerable<VerificationResultItem> results)
    {
        Mode = mode;
        _resultsBySourcePath = results.ToDictionary(result => result.SourceFile.FullPath, StringComparer.Ordinal);
    }

    public static CheckFindings None { get; } = new(VerificationMode.Quick, []);

    public VerificationMode Mode { get; }

    /// <summary>
    /// Returns null if the check did not compare this file with this backup.
    /// </summary>
    public FileMatchStatus? Find(MediaFile sourceFile, string destinationRootPath) =>
        _resultsBySourcePath.TryGetValue(sourceFile.FullPath, out VerificationResultItem? result)
            ? result.DestinationStatuses.Values.FirstOrDefault(status => string.Equals(
                status.DestinationRootPath,
                destinationRootPath,
                StringComparison.Ordinal))
            : null;
}
