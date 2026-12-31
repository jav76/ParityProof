using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// What the window shows around the verdict: the next action, the facts about the check, the strips and the guide
/// before the first check.
/// </summary>
public sealed partial class MainViewModel
{
    private int _cardMapCellCount = CARD_MAP_CELL_COUNT;
    private bool _isFittingCardMap;

    /// <summary>
    /// Copying is the action to highlight. Never together with <see cref="IsCheckNext"/>.
    /// </summary>
    public bool IsCopyNext => HasUnprotectedFiles && Verdict.Kind is SafetyVerdictKind.Unsafe or SafetyVerdictKind.Partial;

    /// <summary>
    /// Checking is the action to highlight. After a safe result nothing is, so that the app never nudges anyone
    /// towards formatting the card.
    /// </summary>
    public bool IsCheckNext => !IsCopyNext && Verdict.Kind != SafetyVerdictKind.Safe;

    public string CheckButtonText => Verdict.Kind == SafetyVerdictKind.NotChecked ? "Check backups" : "Check again";

    public string CopyButtonText => $"Copy {FormatFileCount(UnprotectedFileCount)}";

    /// <summary>
    /// For example "Quick check of 1,169 files (54.30 GB) in 41 s." Null without a current result.
    /// </summary>
    public string? CheckFacts => InputsChangedReason is null && LastVerificationSummary is { TotalFiles: > 0 } summary
        ? $"{FormatScanMode(summary.Mode)} check of {FormatFileCount(summary.TotalFiles)} ({FormatBytes(summary.TotalBytes)}) " +
            $"in {FormatDuration(summary.Duration)}."
        : null;

    /// <summary>
    /// The lanes of the parity strip while there is no result to show in them, otherwise null.
    /// </summary>
    public IReadOnlyList<ParityStripProgress>? UncheckedBackups => CardMap is { CellCount: > 0 }
        ? null
        : BackupNames.MakeDistinct(Destinations.Select(backup => backup.ToModel()).ToList())
            .Where(backup => backup.IsEnabled)
            .Select(backup => new ParityStripProgress(backup.Name, CheckedCount: 0, FileCount: 0))
            .ToList();

    public bool IsStripShown => !IsOperationActive && (UncheckedBackups?.Count ?? CardMap!.Rows.Count) > 0;

    public bool IsFileListEmpty => AllItems.Count == 0;

    /// <summary>
    /// Search and columns do nothing without a list.
    /// </summary>
    public bool AreFileToolsShown => !IsFileListEmpty || IsDuplicatesTabActive;

    public bool IsSetupGuideShown => !IsOperationActive && Verdict.Kind == SafetyVerdictKind.NotChecked;

    public IReadOnlyList<SetupStep> SetupSteps
    {
        get
        {
            bool hasCard = !string.IsNullOrWhiteSpace(SourcePath);
            string backups = string.Join(", ", Destinations.Where(backup => backup.IsEnabled).Select(backup => backup.Name));
            return
            [
                new SetupStep(1, "Choose the card", hasCard ? SourcePath : "Insert it, or browse to its folder.", hasCard),
                new SetupStep(
                    2,
                    "Add your backups",
                    backups.Length > 0 ? backups : "Choose the folder on each drive that should hold the same files.",
                    backups.Length > 0),
                new SetupStep(
                    3,
                    "Check the backups",
                    "Press Check backups. This only reads: nothing changes on the card or the backups.",
                    IsDone: false)
            ];
        }
    }

    public string EmptyFileListText => (IsOperationActive, Verdict.Kind) switch
    {
        (true, _) => "Your files are listed here after the check.",
        (_, SafetyVerdictKind.NotChecked) => "Your files are listed here after the first check.",
        (_, SafetyVerdictKind.InputsChanged) => "Your files are listed here after the next check.",
        _ => "There are no files to list."
    };

    /// <summary>
    /// Divides the card into as many cells as the parity strip has room for. Call it when that number changes.
    /// </summary>
    internal void FitCardMap(int cellCapacity)
    {
        if (cellCapacity > 0)
        {
            _cardMapCellCount = cellCapacity;
            _ = FitCardMapAsync();
        }
    }

    // One at a time: while the window is resized, only the last width matters.
    private async Task FitCardMapAsync()
    {
        if (_isFittingCardMap)
        {
            return;
        }

        _isFittingCardMap = true;
        while (CardMap is { } map && map.CellCount != Math.Min(_cardMapCellCount, map.Files.Count))
        {
            int cellCount = _cardMapCellCount;
            ParityMap fitted = await Task.Run(() => map.WithCellCount(cellCount)).ConfigureAwait(true);

            // The results can be gone, or new ones can have arrived.
            if (ReferenceEquals(map, CardMap))
            {
                CardMap = fitted;
            }
        }

        _isFittingCardMap = false;
    }

    partial void OnCardMapChanged(ParityMap? value)
    {
        _ = FitCardMapAsync();
    }

    private void NotifyVerdictChanged()
    {
        OnPropertyChanged(nameof(Verdict));
        OnPropertyChanged(nameof(CheckFacts));
        OnPropertyChanged(nameof(CheckButtonText));
        OnPropertyChanged(nameof(IsCopyNext));
        OnPropertyChanged(nameof(IsCheckNext));
        OnPropertyChanged(nameof(IsSetupGuideShown));
        OnPropertyChanged(nameof(EmptyFileListText));
        NotifyExportChanged();
    }

    private void NotifyExportChanged()
    {
        OnPropertyChanged(nameof(CanExportReport));
        ExportReportCommand.NotifyCanExecuteChanged();
    }

    private void NotifySetupChanged()
    {
        OnPropertyChanged(nameof(SetupSteps));
        OnPropertyChanged(nameof(UncheckedBackups));
        OnPropertyChanged(nameof(IsStripShown));
    }

    private static string FormatFileCount(int count) => count == 1 ? "1 file" : $"{count:N0} files";

    private static string FormatDuration(TimeSpan duration) => duration.TotalSeconds switch
    {
        < 1 => "less than 1 s",
        < 60 => $"{(int)duration.TotalSeconds} s",
        < 3600 => $"{duration.Minutes} min {duration.Seconds} s",
        _ => $"{(int)duration.TotalHours} h {duration.Minutes} min"
    };
}
