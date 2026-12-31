using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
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
    private int _cardLookCount;

    // Null until the first look at the folder has ended.
    private bool? _isCardFound;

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
    /// The lanes of the parity strip while there is no current result to show in them, otherwise null.
    /// </summary>
    public IReadOnlyList<ParityStripProgress>? UncheckedBackups => InputsChangedReason is null && CardMap is { CellCount: > 0 }
        ? null
        : NameBackups()
            .Where(backup => backup.IsEnabled)
            .Select(backup => new ParityStripProgress(backup.Name, CheckedCount: 0, FileCount: 0))
            .ToList();

    public bool IsStripShown => !IsOperationActive && (UncheckedBackups?.Count ?? CardMap!.Rows.Count) > 0;

    public bool AreCountsShown => HasResults && InputsChangedReason is null;

    /// <summary>
    /// The files stay listed when a copy stops, so that it can be repeated, but the backups are different by then.
    /// </summary>
    public bool IsFileListOutdated => LastVerificationSummary is not null && InputsChangedReason is not null;

    public bool IsFileListEmpty => AllItems.Count == 0;

    /// <summary>
    /// Search and columns do nothing without a list.
    /// </summary>
    public bool AreFileToolsShown => !IsFileListEmpty || IsDuplicatesTabActive;

    public bool IsSetupGuideShown => !IsOperationActive && Verdict.Kind == SafetyVerdictKind.NotChecked;

    /// <summary>
    /// Tells if the folder of the card is there. Can take minutes to answer.
    /// </summary>
    internal Func<string, bool> DoesCardFolderExist { get; set; } = Directory.Exists;

    /// <summary>
    /// The look at the folder of the card that began last.
    /// </summary>
    internal Task LatestCardLook { get; private set; } = Task.CompletedTask;

    public IReadOnlyList<SetupStep> SetupSteps
    {
        get
        {
            string card = (string.IsNullOrWhiteSpace(SourcePath), _isCardFound) switch
            {
                (true, _) => "Insert it, or browse to its folder.",
                (_, false) => "This folder was not found.",
                _ => SourcePath
            };
            string backups = string.Join(", ", NameBackups().Where(backup => backup.IsEnabled).Select(backup => backup.Name));
            return
            [
                new SetupStep(1, "Choose the card", card, IsDone: _isCardFound == true),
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

    private void LookForNewCard()
    {
        _isCardFound = null;
        OnPropertyChanged(nameof(SetupSteps));
        LookForCard();
    }

    private void LookForCard() => LatestCardLook = LookForCardAsync();

    private async Task LookForCardAsync()
    {
        int look = ++_cardLookCount;
        string path = SourcePath?.Trim() ?? string.Empty;

        // Its own thread, because a server that is switched off can keep it waiting for minutes.
        bool isFound = await Task.Factory.StartNew(
            () => DoesCardFolderExist(path),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).ConfigureAwait(
                ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.ForceYielding);
        if (look != _cardLookCount)
        {
            return;
        }

        if (isFound != _isCardFound)
        {
            _isCardFound = isFound;
            OnPropertyChanged(nameof(SetupSteps));
        }

        // Another card can be in its place when it is back, so the results do not come back with it.
        if (!isFound && (HasAnyResults || IsOperationActive))
        {
            InvalidateVerificationResults("The card was disconnected");
        }
    }

    private void NotifyVerdictChanged()
    {
        OnPropertyChanged(nameof(Verdict));
        OnPropertyChanged(nameof(CheckFacts));
        OnPropertyChanged(nameof(CheckButtonText));
        OnPropertyChanged(nameof(IsCopyNext));
        OnPropertyChanged(nameof(IsCheckNext));
        OnPropertyChanged(nameof(IsSetupGuideShown));
        OnPropertyChanged(nameof(IsFileListOutdated));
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
