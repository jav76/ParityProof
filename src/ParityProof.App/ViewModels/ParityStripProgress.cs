using System.Collections.Generic;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// What a lane of the parity strip shows while there is no final result: that nothing was checked, or what a check has
/// found so far.
/// </summary>
public sealed record ParityStripProgress(string BackupName)
{
    /// <summary>
    /// The results so far. Null while nothing is known about the files.
    /// </summary>
    public IReadOnlyList<ParityMapCell>? Cells { get; init; }

    /// <summary>
    /// There is a result, but it is not shown while duplicates are looked for. The lane is then empty.
    /// </summary>
    public bool IsResultHidden { get; init; }
}
