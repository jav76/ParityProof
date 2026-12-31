using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Decides which files of a card the list shows, and in which order. Every condition that is set must match.
/// </summary>
/// <param name="Range">Positions in <see cref="ParityMap.Files"/>.</param>
/// <param name="Text">A part of the relative path. Upper and lower case are the same.</param>
internal sealed record FileListFilter(ParityMapRange? Range = null, StatusKind? Status = null, string Text = "")
{
    /// <summary>
    /// Returns the matching files: problems first, the most serious ones at the top, then in the order they were shot.
    /// </summary>
    /// <param name="files">Every file of the card, in the order of <see cref="ParityMap.Files"/>.</param>
    public IReadOnlyList<MediaItemViewModel> Apply(IReadOnlyList<MediaItemViewModel> files)
    {
        IEnumerable<MediaItemViewModel> filesInRange = Range is ParityMapRange range
            ? files.Skip(range.FirstFileIndex).Take(range.FileCount)
            : files;
        return filesInRange.Where(Matches).OrderBy(file => GetRank(file.StatusKind)).ToList();
    }

    private bool Matches(MediaItemViewModel file) =>
        (Status is null || file.StatusKind == Status) &&
        file.RelativePath.Contains(Text, StringComparison.OrdinalIgnoreCase);

    private static int GetRank(StatusKind status) => status switch
    {
        StatusKind.Corrupt => 0,
        StatusKind.Missing => 1,
        StatusKind.Partial => 2,
        StatusKind.Verified => 4,
        _ => 3
    };
}
