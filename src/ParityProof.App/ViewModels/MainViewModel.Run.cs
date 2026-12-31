using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using ParityProof.App.Operations;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// The running operation, and what the strips show while there is no result or while it must not be seen.
/// </summary>
public sealed partial class MainViewModel
{
    public RunViewModel Run { get; } = new();

    /// <summary>
    /// The lanes of the parity strip whenever it must not show a final result, otherwise null. Never null while an operation
    /// runs.
    /// </summary>
    public IReadOnlyList<ParityStripProgress>? StripProgress => (IsOperationActive, _shownOperation.Kind, CurrentMap) switch
    {
        (false, _, not null) => null,

        // The scan leaves the result as it is, so "not checked" would be wrong. Shown under another operation, the result
        // would be too.
        (true, OperationKind.DuplicateScan, { } map) => map.Rows
            .Select(row => new ParityStripProgress(row.Destination.Name) { IsResultHidden = true })
            .ToList(),
        (true, OperationKind.Verification, _) when Run.StripProgress is { } lanes => lanes,
        _ => Setup.Inputs.Backups
            .Where(backup => backup.IsEnabled)
            .Select(backup => new ParityStripProgress(backup.Name))
            .ToList()
    };

    public bool IsStripShown => (StripProgress?.Count ?? CardMap!.Rows.Count) > 0;

    private ParityMap? CurrentMap => InputsChangedReason is null && CardMap is { CellCount: > 0 } map ? map : null;

    private void OnRunPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunViewModel.StripProgress))
        {
            OnPropertyChanged(nameof(StripProgress));
            OnPropertyChanged(nameof(IsStripShown));
        }

        // Without a backup there are no lanes that could change.
        if (e.PropertyName is nameof(RunViewModel.StripProgress) or nameof(RunViewModel.Display))
        {
            _ = ListNewProblemsAsync();
        }
    }
}
