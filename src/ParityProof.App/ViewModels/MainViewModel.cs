using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParityProof.App.Operations;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Core.Utils;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Reporting;
using ParityProof.Platform.Common;
using Serilog;

namespace ParityProof.App.ViewModels;

public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    private static readonly ILogger _logger = AppLogger.ForContext<MainViewModel>();

    private static readonly OperationTexts _verificationTexts = new(
        Kind: OperationKind.Verification,
        CancelledMessage: "Verification cancelled by user.",
        FailedMessagePrefix: "Verification failed: ");

    private static readonly OperationTexts _duplicateScanTexts = new(
        Kind: OperationKind.DuplicateScan,
        CancelledMessage: "Duplicate scan cancelled by user.",
        FailedMessagePrefix: "Duplicate scan failed: ");

    private static readonly OperationTexts _backupCopyTexts = new(
        Kind: OperationKind.BackupCopy,
        CancelledMessage: "File copy cancelled by user.",
        FailedMessagePrefix: "Backup copy failed: ");

    private readonly IVerificationEngine _verificationEngine;
    private readonly IMediaCopier _mediaCopier;
    private readonly DuplicateScan _duplicateScan;
    private readonly OperationSession _session = new();

    private IReadOnlyList<VerificationResultItem> _lastResults = Array.Empty<VerificationResultItem>();
    private int _verificationInputsVersion;
    private int _operationInputsVersion;
    private OperationSnapshot _shownOperation = OperationSnapshot.Idle;

    // Every run sets this before anything else, because a failure before its first step has no kind in the snapshot.
    private OperationTexts _operationTexts = _verificationTexts;

    // Why the results went away since the last copy started. Only the first reason counts.
    private string? _changeSinceCopyStart;

    // Belongs to the run that is active. Shown at its end, whatever becomes of the verification after the copy.
    private string? _copyProblemText;

    private sealed record OperationTexts(OperationKind Kind, string CancelledMessage, string FailedMessagePrefix);

    private bool HaveInputsChangedSinceStart => _operationInputsVersion != _verificationInputsVersion;

    public string AppVersionDisplay => BuildInfo.Current.DisplayVersion;
    public string WindowTitle => $"ParityProof - {BuildInfo.Current.DisplayVersion}";
    public string BuildCommitSha => BuildInfo.Current.CommitSha;
    public string BuildSemVer => BuildInfo.Current.SemVer;
    public string BuildConfiguration => BuildInfo.Current.IsDebug ? "Debug" : "Release";

    public const double MIN_TEXT_SCALE = 0.85;
    public const double MAX_TEXT_SCALE = 1.60;
    public const double DEFAULT_TEXT_SCALE = 1.0;
    public const double TEXT_SCALE_STEP = 0.10;
    public const double DEFAULT_SIDEBAR_WIDTH = 300;
    public const double DEFAULT_INSPECTOR_WIDTH = 360;

    /// <summary>
    /// Used until the parity strip knows how many cells it has room for. This is about its capacity at 1440 px.
    /// </summary>
    internal const int CARD_MAP_CELL_COUNT = 200;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextScalePercentageText))]
    [NotifyPropertyChangedFor(nameof(CanIncreaseScale))]
    [NotifyPropertyChangedFor(nameof(CanDecreaseScale))]
    private double _textScale = DEFAULT_TEXT_SCALE;

    public string TextScalePercentageText => $"{Math.Round(TextScale * 100):0}%";
    public bool CanIncreaseScale => TextScale < MAX_TEXT_SCALE - 0.01;
    public bool CanDecreaseScale => TextScale > MIN_TEXT_SCALE + 0.01;

    [RelayCommand]
    public void IncreaseTextScale()
    {
        TextScale = Math.Min(MAX_TEXT_SCALE, Math.Round((TextScale + TEXT_SCALE_STEP) * 100.0) / 100.0);
    }

    [RelayCommand]
    public void DecreaseTextScale()
    {
        TextScale = Math.Max(MIN_TEXT_SCALE, Math.Round((TextScale - TEXT_SCALE_STEP) * 100.0) / 100.0);
    }

    [RelayCommand]
    public void ResetTextScale()
    {
        TextScale = DEFAULT_TEXT_SCALE;
    }

    [RelayCommand]
    public void SetTextScale(string scaleString)
    {
        if (double.TryParse(scaleString, System.Globalization.CultureInfo.InvariantCulture, out double parsedScale))
        {
            TextScale = Math.Clamp(parsedScale, MIN_TEXT_SCALE, MAX_TEXT_SCALE);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeVariant))]
    private ThemeChoice _theme = ThemeChoice.System;

    public IReadOnlyList<ThemeChoice> ThemeChoices { get; } = Enum.GetValues<ThemeChoice>();

    public ThemeVariant ThemeVariant => Theme switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };

    internal event EventHandler? PreferencesResetRequested;

    // Not while an operation runs: another mode or file filter would discard its results.
    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private void ResetPreferences() => PreferencesResetRequested?.Invoke(this, EventArgs.Empty);

    internal event EventHandler? SearchFocusRequested;

    [RelayCommand]
    private void FocusSearch() => SearchFocusRequested?.Invoke(this, EventArgs.Empty);

    public string CancelConfirmationMessage => _shownOperation.Kind == OperationKind.BackupCopy
        ? "Any partial file transfer will be safely removed."
        : "Verification progress will stop immediately.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartOperation))]
    [NotifyPropertyChangedFor(nameof(CanStartCopy))]
    [NotifyPropertyChangedFor(nameof(CanExportReport))]
    [NotifyPropertyChangedFor(nameof(StripProgress))]
    [NotifyPropertyChangedFor(nameof(IsStripShown))]
    [NotifyPropertyChangedFor(nameof(IsSetupGuideShown))]
    [NotifyPropertyChangedFor(nameof(EmptyFileListText))]
    [NotifyCanExecuteChangedFor(nameof(ExportReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScanDuplicatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyMissingCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResetPreferencesCommand))]
    private bool _isOperationActive;

    [ObservableProperty]
    private bool _isCancelling;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CancelConfirmationMessage))]
    private bool _showCancelConfirmation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private Notice? _notice;

    public bool HasNotice => Notice is not null;

    internal VerificationSummary? LastVerificationSummary
    {
        get;
        private set
        {
            field = value;
            NotifyVerdictChanged();
        }
    }

    // Set as soon as the last results stop describing the card and its backups, and kept until the next verification.
    private string? InputsChangedReason
    {
        get;
        set
        {
            field = value;
            NotifyVerdictChanged();
            OnPropertyChanged(nameof(StripProgress));
            OnPropertyChanged(nameof(IsStripShown));
            OnPropertyChanged(nameof(AreCountsShown));
        }
    }

    /// <summary>
    /// Worked out from the current results, so no message or operation can overwrite it.
    /// </summary>
    public SafetyVerdict Verdict => (InputsChangedReason, LastVerificationSummary) switch
    {
        ({ } reason, _) => SafetyVerdict.InputsChanged(reason),
        (_, { } summary) => SafetyVerdict.From(summary),
        _ => SafetyVerdict.NotChecked
    };

    [RelayCommand]
    private void DismissNotice()
    {
        Notice = null;
    }

    [ObservableProperty]
    private int _totalFiles;

    [ObservableProperty]
    private int _verifiedCount;

    [ObservableProperty]
    private int _missingCount;

    [ObservableProperty]
    private int _partialCount;

    [ObservableProperty]
    private int _corruptCount;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _activeTab = "All";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AreFileToolsShown))]
    private bool _isDuplicatesTabActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AreCountsShown))]
    private bool _hasResults;

    // Missing, partially verified and corrupt files: everything Copy to Backup would transfer.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnprotectedFiles))]
    [NotifyPropertyChangedFor(nameof(CanStartCopy))]
    [NotifyPropertyChangedFor(nameof(CopyButtonText))]
    [NotifyPropertyChangedFor(nameof(IsCopyNext))]
    [NotifyPropertyChangedFor(nameof(IsCheckNext))]
    [NotifyCanExecuteChangedFor(nameof(CopyMissingCommand))]
    private int _unprotectedFileCount;

    public bool HasUnprotectedFiles => UnprotectedFileCount > 0;

    [ObservableProperty]
    private string _reclaimableSpaceFormatted = "0 B";

    [ObservableProperty]
    private int _duplicateFilesCount;

    [ObservableProperty]
    private int _crossDestinationRedundantCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDuplicateCountShown))]
    private bool _hasDuplicates;

    // Never HiddenByFilter: that is derived below, so it cannot disagree with the visible list.
    private DuplicateState _duplicateOutcome = DuplicateState.NotScanned;
    private int _duplicateCheckedBackupCount;
    private int _duplicateUncheckedBackupCount;

    public DuplicateState DuplicateState =>
        _duplicateOutcome == DuplicateState.HasGroups && FilteredDuplicateGroups.Count == 0
            ? DuplicateState.HiddenByFilter
            : _duplicateOutcome;

    public bool HasVisibleDuplicateGroups => DuplicateState == DuplicateState.HasGroups;

    public bool HasDuplicateScanResult => _duplicateOutcome is DuplicateState.NoneFound or DuplicateState.HasGroups;

    public bool CanFilterDuplicateGroups => _duplicateOutcome == DuplicateState.HasGroups;

    public bool IsDuplicateAllClear => DuplicateState == DuplicateState.NoneFound;

    public bool IsDuplicateScanNeeded => DuplicateState == DuplicateState.NotScanned;

    public bool CanScanDuplicatesAgain => !IsDuplicateScanNeeded;

    public bool AreDuplicateGroupsHiddenByFilter => DuplicateState == DuplicateState.HiddenByFilter;

    public string DuplicateMessage => DuplicateState switch
    {
        DuplicateState.NotScanned => "Duplicates have not been checked yet.",
        DuplicateState.NoSourceMedia => "No media found on the card, so backups were not checked for duplicates.",
        DuplicateState.NoneFound => $"No duplicates found on {FormatBackupCount(_duplicateCheckedBackupCount)}.",
        DuplicateState.HiddenByFilter => "No groups match this filter.",
        _ => string.Empty
    };

    public string DuplicateMessageDetail => DuplicateState switch
    {
        DuplicateState.NotScanned when _duplicateUncheckedBackupCount > 0 => FormatUncheckedBackups(),
        DuplicateState.NotScanned => "Scan to find extra copies of this card's files on your backups.",
        DuplicateState.NoSourceMedia => "Check the source folder and the media filter.",
        DuplicateState.NoneFound when _duplicateUncheckedBackupCount > 0 => FormatUncheckedBackups(),
        DuplicateState.NoneFound => "Only copies of files on this card were compared.",
        DuplicateState.HiddenByFilter => "Clear the search and group filter to see all groups.",
        _ => string.Empty
    };

    private static string FormatBackupCount(int count) => count == 1 ? "1 backup" : $"{count} backups";

    private string FormatUncheckedBackups() =>
        $"{FormatBackupCount(_duplicateUncheckedBackupCount)} {(_duplicateUncheckedBackupCount == 1 ? "was" : "were")} " +
        "not connected, so not checked for duplicates.";

    private void NotifyDuplicateStateChanged()
    {
        OnPropertyChanged(nameof(DuplicateState));
        OnPropertyChanged(nameof(HasVisibleDuplicateGroups));
        OnPropertyChanged(nameof(HasDuplicateScanResult));
        OnPropertyChanged(nameof(CanFilterDuplicateGroups));
        OnPropertyChanged(nameof(IsDuplicateAllClear));
        OnPropertyChanged(nameof(IsDuplicateScanNeeded));
        OnPropertyChanged(nameof(CanScanDuplicatesAgain));
        OnPropertyChanged(nameof(AreDuplicateGroupsHiddenByFilter));
        OnPropertyChanged(nameof(DuplicateMessage));
        OnPropertyChanged(nameof(DuplicateMessageDetail));
    }

    [ObservableProperty]
    private string _duplicateFilterMode = "All";

    partial void OnDuplicateFilterModeChanged(string value)
    {
        ApplyDuplicateFilter();
    }

    [RelayCommand]
    private void ClearDuplicateFilters()
    {
        SearchText = string.Empty;
        DuplicateFilterMode = "All";
        ApplyFilter();
    }

    public bool CanStartOperation => !IsOperationActive;
    public bool CanStartCopy => HasUnprotectedFiles && !IsOperationActive;

    /// <summary>
    /// The backups that the shown results are about, with names that tell them apart. The list of backups can have
    /// changed since then.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<BackupDestination> _checkedBackups = [];

    public ObservableRangeCollection<MediaItemViewModel> AllItems { get; } = new();
    public ObservableRangeCollection<MediaItemViewModel> FilteredItems { get; } = new();
    public ObservableRangeCollection<DuplicateGroupViewModel> AllDuplicateGroups { get; } = new();
    public ObservableRangeCollection<DuplicateGroupViewModel> FilteredDuplicateGroups { get; } = new();

    public SetupViewModel Setup { get; }

    public InspectorViewModel Inspector { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HighlightedFile))]
    private MediaItemViewModel? _selectedMediaItem;

    /// <summary>
    /// The file to mark in the parity strip.
    /// </summary>
    public VerificationResultItem? HighlightedFile => SelectedMediaItem?.Item;

    /// <summary>
    /// The results of the last verification for the parity strip. Its files are in the same order as
    /// <see cref="AllItems"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StripProgress))]
    [NotifyPropertyChangedFor(nameof(IsStripShown))]
    private ParityMap? _cardMap;

    /// <summary>
    /// The files that are selected in the parity strip, as positions in <see cref="CardMap"/>.
    /// </summary>
    [ObservableProperty]
    private ParityMapRange? _selectedRange;

    // The filter behind the visible list. The search text can be ahead of it.
    private FileListFilter _fileFilter = new();

    // The list deselects the selected file and selects it again when its files are replaced.
    private bool _isReplacingListedFiles;

    // The final results take the place of the live ones. In between there are none for a moment, and nothing may be hidden
    // because of that: the keyboard focus would move on to the button that starts the next check.
    private bool _isReplacingResults;

    public bool IsRangeShown => _fileFilter.Range is not null && !IsDuplicatesTabActive;

    public string RangeText => _fileFilter.Range is ParityMapRange range && CardMap is not null
        ? $"Showing only {ParityMapText.DescribeFiles(CardMap, range)}"
        : string.Empty;

    public bool AreAllFilesHiddenByFilter => AllItems.Count > 0 && FilteredItems.Count == 0;

    public string HiddenFilesDetail
    {
        get
        {
            List<string> conditions = [];
            if (_fileFilter.Status is StatusKind status)
            {
                conditions.Add($"Status: {status}.");
            }

            if (_fileFilter.Range is ParityMapRange range && CardMap is not null)
            {
                conditions.Add($"Range: {ParityMapText.DescribeFiles(CardMap, range)}.");
            }

            if (_fileFilter.Text.Length > 0)
            {
                conditions.Add($"Search: \"{_fileFilter.Text}\".");
            }

            if (IsFileListLive)
            {
                conditions.Add(LiveFilterDetail);
            }

            return string.Join(' ', conditions);
        }
    }

    partial void OnSelectedRangeChanged(ParityMapRange? value)
    {
        if (value is not null && IsDuplicatesTabActive)
        {
            // The range does not apply to duplicate groups, so selecting one would seem to do nothing.
            ActiveTab = "All";
            return;
        }

        ApplyFileFilter();
    }

    [RelayCommand]
    private void ClearRange()
    {
        SelectedRange = null;
    }

    [RelayCommand]
    private void ClearFileFilters()
    {
        SelectedRange = null;
        SearchText = string.Empty;
        if (!IsDuplicatesTabActive)
        {
            ActiveTab = "All";
        }

        ApplyFilter();
    }

    partial void OnSelectedMediaItemChanged(MediaItemViewModel? value)
    {
        if (_isReplacingListedFiles || _isReplacingResults)
        {
            return;
        }

        if (value is null)
        {
            IsInspectorOpen = false;
            Inspector.Clear();
        }
        else
        {
            Inspector.Show(value);
            IsInspectorOpen = true;
        }
    }

    [ObservableProperty]
    private bool _isInspectorOpen;

    partial void OnIsInspectorOpenChanged(bool value)
    {
        if (value && SelectedMediaItem is not null)
        {
            Inspector.Show(SelectedMediaItem);
        }
    }

    [ObservableProperty]
    private double _sidebarWidth = DEFAULT_SIDEBAR_WIDTH;

    [ObservableProperty]
    private double _inspectorWidth = DEFAULT_INSPECTOR_WIDTH;

    [RelayCommand]
    private void CloseInspector()
    {
        IsInspectorOpen = false;
    }

    [ObservableProperty]
    private bool _showTypeColumn = true;

    [ObservableProperty]
    private bool _showFileColumn = true;

    [ObservableProperty]
    private bool _showSizeColumn = true;

    [ObservableProperty]
    private bool _showStatusColumn = true;

    [ObservableProperty]
    private bool _showBackupColumns = true;

    [ObservableProperty]
    private bool _showFolderColumn = true;

    [RelayCommand]
    private void OpenFile(MediaItemViewModel? item)
    {
        MediaItemViewModel? target = item ?? SelectedMediaItem;
        if (target is not null)
        {
            FileOpener.OpenFile(target.FullPath);
        }
    }

    [RelayCommand]
    private void RevealInFileManager(MediaItemViewModel? item)
    {
        MediaItemViewModel? target = item ?? SelectedMediaItem;
        if (target is not null)
        {
            FileOpener.RevealInFileManager(target.FullPath);
        }
    }

    [RelayCommand]
    private async Task CopyRelativePathAsync(MediaItemViewModel? item)
    {
        MediaItemViewModel? target = item ?? SelectedMediaItem;
        if (target is not null)
        {
            await SetClipboardTextAsync(target.RelativePath).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private async Task CopyFullPathAsync(MediaItemViewModel? item)
    {
        MediaItemViewModel? target = item ?? SelectedMediaItem;
        if (target is not null)
        {
            await SetClipboardTextAsync(target.FullPath).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private async Task CopyHashFingerprintAsync(MediaItemViewModel? item)
    {
        MediaItemViewModel? target = item ?? SelectedMediaItem;
        if (target is null)
        {
            return;
        }

        string hashText = target.HasFullHash
            ? target.FullHashHex
            : target.HasDeepHash
                ? target.DeepHashHex
                : target.HeadHashHex;

        await SetClipboardTextAsync(hashText).ConfigureAwait(false);
    }

    [RelayCommand]
    private void InspectDetails(MediaItemViewModel? item)
    {
        if (item is not null)
        {
            SelectedMediaItem = item;
            IsInspectorOpen = true;
        }
        else if (SelectedMediaItem is not null)
        {
            IsInspectorOpen = true;
        }
    }

    private static async Task SetClipboardTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
                desktop.MainWindow?.Clipboard is not null)
            {
                await desktop.MainWindow.Clipboard.SetTextAsync(text);
            }
        });
    }

    /// <remarks>
    /// Create it on the UI thread. It disposes the setup.
    /// </remarks>
    public MainViewModel(
        IVerificationEngine verificationEngine,
        DuplicateScan duplicateScan,
        IMediaCopier mediaCopier,
        SetupViewModel setup,
        IMediaDetailsReader mediaDetailsReader)
    {
        _verificationEngine = verificationEngine;
        _duplicateScan = duplicateScan;
        _mediaCopier = mediaCopier;
        Setup = setup;
        Inspector = new InspectorViewModel(mediaDetailsReader);

        Setup.InputsChanged += OnInputsChanged;
        Setup.NamesChanged += OnNamesChanged;
        Setup.AvailabilityChanged += OnAvailabilityChanged;
        Setup.DriveNoticed += OnDriveNoticed;
        _session.Changed += ShowOperation;
        Run.PropertyChanged += OnRunPropertyChanged;
    }

    partial void OnIsOperationActiveChanged(bool value) => Setup.IsInUse = value;

    // The user did not ask for this one, so it must not take away a problem they may not have read yet.
    private void OnDriveNoticed(object? sender, string message)
    {
        if (Notice is null or { Severity: NoticeSeverity.Info })
        {
            Notice = new Notice(NoticeSeverity.Info, message);
        }
    }

    // The only way for a change of the setup to take results away. It runs before anything else hears of the change.
    private void OnInputsChanged(object? sender, SetupChange change)
    {
        bool canKeepResults = change.Kind switch
        {
            SetupChangeKind.CardPath => LastVerificationSummary is not null &&
                FolderRules.IsSame(Setup.SourcePath, LastVerificationSummary.SourcePath),
            SetupChangeKind.CardNotFound => !HasAnyResults && !IsOperationActive,
            SetupChangeKind.BackupConnection => !_usedBackupIds.Remove(change.Backup!.Id),
            _ => false
        };
        if (!canKeepResults)
        {
            InvalidateVerificationResults(change.Reason);
        }

        NotifyBackupsShownChanged();
    }

    private void InvalidateVerificationResults(string reason)
    {
        _verificationInputsVersion++;
        _changeSinceCopyStart ??= reason;
        BackupQuestion = null;

        bool hadResults = ClearVerificationResults(reason);
        if (hadResults || IsOperationActive)
        {
            // The first change is the cause: removing a card, for example, also clears the source path.
            InputsChangedReason ??= reason;
        }

        if (!hadResults || IsOperationActive)
        {
            return;
        }

        // "No duplicates found" or a link to the exported report would describe results that are gone.
        if (Notice is { Severity: NoticeSeverity.Info })
        {
            Notice = null;
        }
    }

    private bool HasAnyResults => LastVerificationSummary is not null || AllItems.Count > 0 ||
        _duplicateOutcome != DuplicateState.NotScanned;

    private bool ClearVerificationResults(string reason)
    {
        bool hadResults = HasAnyResults;

        Run.DiscardLiveResults();
        LastVerificationSummary = null;
        _lastResults = Array.Empty<VerificationResultItem>();
        NotifyExportChanged();
        LastExportedReportPath = null;

        SelectedMediaItem = null;
        AllItems.Clear();
        CheckedBackups = [];
        ClearDuplicateResults();
        ClearFileFilters();
        DuplicateFilterMode = "All";
        CardMap = null;

        TotalFiles = 0;
        VerifiedCount = 0;
        PartialCount = 0;
        MissingCount = 0;
        CorruptCount = 0;
        HasResults = false;
        UnprotectedFileCount = 0;
        Setup.CheckRequiredSpace(0);

        if (hadResults)
        {
            _logger.Information("Cleared previous verification results: {Reason}", reason);
        }

        return hadResults;
    }

    private void ClearDuplicateResults()
    {
        AllDuplicateGroups.Clear();
        FilteredDuplicateGroups.Clear();
        DuplicateFilesCount = 0;
        ReclaimableSpaceFormatted = "0 B";
        CrossDestinationRedundantCount = 0;
        HasDuplicates = false;
        _duplicateOutcome = DuplicateState.NotScanned;
        _duplicateCheckedBackupCount = 0;
        _duplicateUncheckedBackupCount = 0;
        NotifyDuplicateStateChanged();
    }

    // Keeps the verdict, but takes the duplicates out of the report it can be exported to.
    private void RetireDuplicateResults()
    {
        ClearDuplicateResults();
        if (LastVerificationSummary is not null)
        {
            LastVerificationSummary = LastVerificationSummary with { DuplicateAnalysis = null };
        }
    }

    // The caller must run ApplyFilter afterwards to fill the visible list.
    private void ApplyDuplicateResult(
        DuplicateAnalysisResult result,
        bool hasSourceMedia,
        int checkedBackupCount,
        int totalBackupCount)
    {
        DuplicateFilesCount = result.TotalDuplicateCopies;
        ReclaimableSpaceFormatted = FormatBytes(result.TotalReclaimableBytes);
        CrossDestinationRedundantCount = result.CrossDestinationRedundantFileCount;
        HasDuplicates = result.TotalDuplicateCopies > 0;
        AllDuplicateGroups.ReplaceAll(result.Groups.Select(group => new DuplicateGroupViewModel(group)).ToList());

        _duplicateCheckedBackupCount = checkedBackupCount;
        _duplicateUncheckedBackupCount = totalBackupCount - checkedBackupCount;
        _duplicateOutcome = (hasSourceMedia, checkedBackupCount, result.Groups.Count) switch
        {
            (false, _, _) => DuplicateState.NoSourceMedia,
            (_, _, > 0) => DuplicateState.HasGroups,
            (_, 0, _) => DuplicateState.NotScanned,
            _ => DuplicateState.NoneFound
        };
    }

    private static Task<int> CountConnectedBackupsAsync(IReadOnlyList<BackupDestination> destinations) =>
        Task.Run(() => DuplicateScan.CountConnectedBackups(destinations));

    private DispatcherTimer? _searchDebounceTimer;

    partial void OnSearchTextChanged(string value)
    {
        if (_searchDebounceTimer is null)
        {
            _searchDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _searchDebounceTimer.Tick += (s, e) => ApplyFilter();
        }
        else
        {
            _searchDebounceTimer.Stop();
        }

        _searchDebounceTimer.Start();
    }

    partial void OnActiveTabChanged(string value)
    {
        IsDuplicatesTabActive = string.Equals(value, "Duplicates", StringComparison.OrdinalIgnoreCase);
        ApplyFileFilter();
    }

    [RelayCommand]
    public void ApplyFilter()
    {
        _searchDebounceTimer?.Stop();
        ApplyFileFilter();
        ApplyDuplicateFilter();
    }

    private void ApplyFileFilter()
    {
        _fileFilter = new FileListFilter(
            SelectedRange,
            Enum.TryParse(ActiveTab, out StatusKind status) ? status : null,
            SearchText.Trim());
        IReadOnlyList<MediaItemViewModel> files = _fileFilter.Apply(AllItems);
        if (SelectedMediaItem is not null && !files.Contains(SelectedMediaItem))
        {
            // Otherwise the list would select a file that the user did not choose.
            SelectedMediaItem = null;
        }

        _isReplacingListedFiles = true;
        FilteredItems.ReplaceAll(files);
        _isReplacingListedFiles = false;

        OnPropertyChanged(nameof(IsRangeShown));
        OnPropertyChanged(nameof(RangeText));
        NotifyFileListChanged();
    }

    private void ApplyDuplicateFilter()
    {
        string filter = SearchText.Trim();
        List<DuplicateGroupViewModel> matchedGroups = new();
        foreach (DuplicateGroupViewModel group in AllDuplicateGroups)
        {
            bool matchesMode = DuplicateFilterMode switch
            {
                "DuplicatesOnly" => group.IsIntraDestination,
                "RedundancyOnly" => !group.IsIntraDestination,
                _ => true
            };

            if (!matchesMode)
            {
                continue;
            }

            if (string.IsNullOrEmpty(filter) ||
                group.FileName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                group.Files.Any(f => f.RelativePath.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                                     f.FullPath.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                matchedGroups.Add(group);
            }
        }

        FilteredDuplicateGroups.ReplaceAll(matchedGroups);
        NotifyDuplicateStateChanged();
    }

    [RelayCommand]
    private void SetActiveTab(string tabName)
    {
        ActiveTab = tabName;
    }

    [RelayCommand]
    private void RequestPauseResume()
    {
        _session.TogglePause();
    }

    [RelayCommand]
    private void RequestCancel()
    {
        if (!IsOperationActive)
        {
            return;
        }

        ShowCancelConfirmation = true;
    }

    [RelayCommand]
    private void ConfirmCancel()
    {
        _session.Cancel();
        ShowCancelConfirmation = false;
    }

    [RelayCommand]
    private void DismissCancel()
    {
        ShowCancelConfirmation = false;
    }

    [RelayCommand]
    private void Cancel()
    {
        RequestCancel();
    }

    // Commands are disabled while an operation runs, but a caller can skip CanExecute. The session refuses a second
    // run too, but only until the first one ends, which is just before its outcome is shown here.
    private bool IsAnotherOperationActive(string requestedOperation)
    {
        if (!IsOperationActive)
        {
            return false;
        }

        _logger.Warning(
            "Ignoring {RequestedOperation} request while {ActiveOperation} is still running",
            requestedOperation,
            _operationTexts.Kind);
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task VerifyAsync()
    {
        if (IsAnotherOperationActive("verification"))
        {
            return;
        }

        await StartVerificationAsync([]);
    }

    private Task StartVerificationAsync(IReadOnlyList<string> turnedOffBackups) =>
        RunAsync(run => VerifyStepAsync(run, turnedOffBackups));

    private async Task RunAsync(Func<OperationRun, Task> operation)
    {
        await _session.RunAsync(operation);
        Setup.GoToProblem();
    }

    private async Task VerifyStepAsync(OperationRun run, IReadOnlyList<string> turnedOffBackups)
    {
        _operationTexts = _verificationTexts;

        if (!Setup.CanCheck())
        {
            return;
        }

        SetupInputs inputs = Setup.Inputs;
        _operationInputsVersion = _verificationInputsVersion;

        _logger.Information(
            "Starting verification for source {SourcePath} with {DestCount} destinations in {Mode} mode",
            inputs.CardPath,
            inputs.Backups.Count(backup => backup.IsEnabled) - turnedOffBackups.Count,
            inputs.Mode);

        // Retire the previous verdict before the first await so a cancelled or failed run cannot leave it behind.
        InputsChangedReason = null;
        ClearVerificationResults("New verification started");
        ActiveTab = "All";
        _usedBackupIds.Clear();

        Task<BackupCoverage?> preparation = PrepareBackupsAsync(run, turnedOffBackups, StartVerificationAsync);
        (VerificationSummary Summary,
            IReadOnlyList<VerificationResultItem> Results,
            ParityMap Map,
            int ConnectedBackupCount,
            BackupCoverage Backups)? outcome =
            await run.StepAsync(OperationKind.Verification, async step =>
            {
                if (await WaitForBackupsAsync(preparation, step).ConfigureAwait(false) is not { } backups)
                {
                    return ((VerificationSummary, IReadOnlyList<VerificationResultItem>, ParityMap, int, BackupCoverage)?)null;
                }

                LiveResults liveResults = new(backups.Checked, _cardMapCellCount);
                (VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results) verified =
                    await _verificationEngine.VerifyAsync(
                        inputs.CardPath,
                        backups.Checked,
                        inputs.Mode,
                        inputs.FileFilter,
                        step.Report<VerificationProgress>(report =>
                        {
                            liveResults.Add(report);
                            return OperationProgress.From(report) with { LiveResults = liveResults };
                        }),
                        step.CancellationToken,
                        step.PauseToken,
                        inputs.ScansForDuplicates).ConfigureAwait(false);
                int connectedBackups = inputs.ScansForDuplicates
                    ? await CountConnectedBackupsAsync(backups.Checked).ConfigureAwait(false)
                    : 0;
                ParityMap builtMap = ParityMap.Build(verified.Results, backups.Checked, _cardMapCellCount);
                return (verified.Summary, verified.Results, builtMap, connectedBackups, backups);
            }).ConfigureAwait(true);
        if (outcome is not { } finished)
        {
            return;
        }

        // Nothing may be awaited from here on: the inputs could change between this check and the end of the run.
        if (HaveInputsChangedSinceStart)
        {
            _logger.Warning(
                "Discarding verification results for {SourcePath}: inputs changed during the run",
                inputs.CardPath);
            Notice = new Notice(
                NoticeSeverity.Warning,
                "Inputs changed during verification. Results were discarded; check again before formatting.");
            Run.ExpectNoResult();
            return;
        }

        ApplyVerificationResults(
            finished.Summary.WithBackups(finished.Backups),
            finished.Results,
            finished.Map,
            inputs.ScansForDuplicates,
            finished.ConnectedBackupCount,
            finished.Backups);
    }

    internal void ApplyVerificationResults(
        VerificationSummary summary,
        IReadOnlyList<VerificationResultItem> results,
        ParityMap map,
        bool scannedDuplicates,
        int connectedBackupCount,
        BackupCoverage backups)
    {
        // Everything on screen comes from the final results from here on. A filter or sort chosen during the check goes
        // too, because it could hide the problems.
        VerificationResultItem? selectedFile = HighlightedFile;
        bool wasInspectorOpen = IsInspectorOpen;
        _isReplacingResults = true;
        ClearVerificationResults("Verification completed");

        LastVerificationSummary = summary;
        _lastResults = results;
        NotifyExportChanged();

        TotalFiles = summary.TotalFiles;
        VerifiedCount = summary.FullyVerifiedFiles;
        PartialCount = summary.PartiallyVerifiedFiles;
        MissingCount = summary.MissingFiles;
        CorruptCount = summary.CorruptFiles;

        ShowFiles(map, backups.Checked);

        if (scannedDuplicates)
        {
            ApplyDuplicateResult(
                summary.DuplicateAnalysis ?? DuplicateAnalysisResult.Empty,
                hasSourceMedia: summary.TotalFiles > 0,
                connectedBackupCount,
                backups.Checked.Count + backups.NotConnected.Count);

            if (!HasDuplicateScanResult)
            {
                LastVerificationSummary = summary with { DuplicateAnalysis = null };
            }
        }

        HasResults = true;
        UnprotectedFileCount = summary.MissingFiles + summary.PartiallyVerifiedFiles + summary.CorruptFiles;

        _isReplacingResults = false;
        ApplyFilter();
        if (AllItems.FirstOrDefault(item => item.Item == selectedFile) is { } selected)
        {
            SelectedMediaItem = selected;
            IsInspectorOpen = wasInspectorOpen;
        }

        _logger.Information(
            "Verification completed in {Duration:F1}s: {Verified} verified, {Partial} partial, {Missing} missing, {Corrupt} corrupt, safety status {SafetyStatus}",
            summary.Duration.TotalSeconds,
            summary.FullyVerifiedFiles,
            summary.PartiallyVerifiedFiles,
            summary.MissingFiles,
            summary.CorruptFiles,
            summary.SafetyStatus);

        // Refresh destination capacities and check for potential space exhaustion
        long unprotectedBytes = results
            .Where(r => !r.IsFullyVerified)
            .Sum(r => r.SourceFile.FileLength);

        Setup.ReadBackups();
        if (HasUnprotectedFiles)
        {
            Setup.CheckRequiredSpace(unprotectedBytes);
        }
    }

    private void ShowFiles(ParityMap map, IReadOnlyList<BackupDestination> backups)
    {
        CheckedBackups = backups;
        AllItems.ReplaceAll(CreateItems(map.Files, backups));
        CardMap = map;
    }

    // Everything the window shows about an operation run by the session is set here, or in Run.
    internal void ShowOperation(OperationSnapshot snapshot)
    {
        OperationKind? previousKind = _shownOperation.Kind;
        _shownOperation = snapshot;
        Run.Show(snapshot);
        if (!ReferenceEquals(_shownOperation, snapshot))
        {
            // A property changed handler paused or cancelled, and what followed is already shown.
            return;
        }

        if (!snapshot.IsActive)
        {
            ShowOperationEnd(snapshot);
            return;
        }

        if (!IsOperationActive)
        {
            Notice = null;
            BackupQuestion = null;
            IsOperationActive = true;
        }

        // The cancel question is left alone: it is about the whole run, so it stays open when the next step starts.
        if (snapshot.Kind != previousKind)
        {
            OnPropertyChanged(nameof(CancelConfirmationMessage));
            OnPropertyChanged(nameof(StripProgress));
            OnPropertyChanged(nameof(EmptyFileListText));
        }

        if (snapshot.State == OperationState.Cancelling && !IsCancelling)
        {
            // Set first, so the window can tell a confirmed cancel from a dismissed question.
            IsCancelling = true;
            ShowCancelConfirmation = false;
        }
    }

    private void ShowOperationEnd(OperationSnapshot snapshot)
    {
        bool hasCurrentResults = snapshot.State == OperationState.Completed && !HaveInputsChangedSinceStart;
        if (!hasCurrentResults)
        {
            DiscardOperationResults();
        }

        switch (snapshot.State)
        {
            case OperationState.Cancelled:
                Notice = new Notice(NoticeSeverity.Info, _operationTexts.CancelledMessage);
                break;
            case OperationState.Failed:
                Notice = new Notice(
                    NoticeSeverity.Error,
                    $"{_operationTexts.FailedMessagePrefix}{snapshot.Error?.Message}");
                break;
        }

        if (_copyProblemText is not null)
        {
            Notice = new Notice(
                Notice is { Severity: NoticeSeverity.Error } ? NoticeSeverity.Error : NoticeSeverity.Warning,
                Notice is null ? _copyProblemText : $"{_copyProblemText} {Notice.Message}");
            _copyProblemText = null;
        }

        IsCancelling = false;

        // Last but one, because the window closes and other operations can start as soon as this changes. The
        // question goes after it: closed any earlier, it would look dismissed and the window would stay open.
        IsOperationActive = false;
        ShowCancelConfirmation = false;
    }

    // A duplicate scan says nothing about backup safety, so it takes back only its own results. A copy that stopped
    // keeps the list of missing files, so it can be repeated, but the backups can have other duplicates by then. A
    // verification without current results must not leave a verdict.
    private void DiscardOperationResults()
    {
        switch (_operationTexts.Kind)
        {
            case OperationKind.DuplicateScan:
            case OperationKind.BackupCopy:
                RetireDuplicateResults();
                break;
            default:
                ClearVerificationResults("Verification did not complete");
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task ScanDuplicatesAsync()
    {
        if (IsAnotherOperationActive("duplicate audit"))
        {
            return;
        }

        await StartDuplicateScanAsync([]);
    }

    private Task StartDuplicateScanAsync(IReadOnlyList<string> turnedOffBackups) =>
        RunAsync(run => ScanDuplicatesStepAsync(run, turnedOffBackups));

    private async Task ScanDuplicatesStepAsync(OperationRun run, IReadOnlyList<string> turnedOffBackups)
    {
        _operationTexts = _duplicateScanTexts;

        if (!Setup.CanScanForDuplicates())
        {
            return;
        }

        SetupInputs inputs = Setup.Inputs;
        _operationInputsVersion = _verificationInputsVersion;

        _logger.Information(
            "Starting duplicate scan for source {SourcePath} across {DestCount} destinations",
            inputs.CardPath,
            inputs.Backups.Count(backup => backup.IsEnabled) - turnedOffBackups.Count);

        // Retire earlier results before the first await so a cancelled or failed scan cannot leave them behind.
        RetireDuplicateResults();

        Task<BackupCoverage?> preparation = PrepareBackupsAsync(run, turnedOffBackups, StartDuplicateScanAsync);
        (DuplicateScanResult Result, int BackupCount)? outcome = await run.StepAsync(OperationKind.DuplicateScan, async step =>
        {
            if (await WaitForBackupsAsync(preparation, step).ConfigureAwait(false) is not { } backups)
            {
                return ((DuplicateScanResult, int)?)null;
            }

            DuplicateScanResult result = await _duplicateScan.RunAsync(
                inputs.CardPath,
                backups.Checked,
                inputs.Mode,
                inputs.FileFilter,
                step.Report<VerificationProgress>(OperationProgress.From),
                step.CancellationToken,
                step.PauseToken).ConfigureAwait(false);
            return (result, backups.Checked.Count + backups.NotConnected.Count);
        }).ConfigureAwait(true);
        if (outcome is not { } finished)
        {
            return;
        }

        // Nothing may be awaited from here on: the inputs could change between this check and the end of the run.
        if (HaveInputsChangedSinceStart)
        {
            _logger.Warning(
                "Discarding duplicate scan results for {SourcePath}: inputs changed during the scan",
                inputs.CardPath);
            Notice = new Notice(
                NoticeSeverity.Warning,
                "Inputs changed during the duplicate scan. Results were discarded; scan again.");
            Run.ExpectNoResult();
            return;
        }

        ApplyDuplicateScanResults(finished.Result, finished.BackupCount);
    }

    private void ApplyDuplicateScanResults(DuplicateScanResult scan, int backupCount)
    {
        DuplicateAnalysisResult result = scan.Analysis;
        ApplyDuplicateResult(result, scan.HasSourceMedia, scan.CheckedBackupCount, backupCount);
        if (!HasDuplicateScanResult)
        {
            Run.ExpectNoResult();
        }

        ActiveTab = "Duplicates";
        ApplyFilter();

        if (LastVerificationSummary is not null && HasDuplicateScanResult)
        {
            LastVerificationSummary = LastVerificationSummary with { DuplicateAnalysis = result };
        }

        string uncheckedBackupsText = _duplicateUncheckedBackupCount > 0 ? $" {FormatUncheckedBackups()}" : string.Empty;
        string outcomeText = _duplicateOutcome switch
        {
            DuplicateState.HasGroups =>
                $"Duplicate scan complete: {result.TotalDuplicateCopies} " +
                $"{(result.TotalDuplicateCopies == 1 ? "duplicate" : "duplicates")} found. " +
                $"{ReclaimableSpaceFormatted} reclaimable.{uncheckedBackupsText}",
            DuplicateState.NoneFound => $"Duplicate scan complete: {DuplicateMessage}{uncheckedBackupsText}",
            DuplicateState.NotScanned => FormatUncheckedBackups(),
            _ => DuplicateMessage
        };
        Notice = new Notice(HasDuplicateScanResult ? NoticeSeverity.Info : NoticeSeverity.Warning, outcomeText);
        Setup.ReadBackups();

        _logger.Information(
            "Duplicate scan completed: {TotalDuplicates} duplicates across {GroupCount} groups, {Reclaimable} reclaimable",
            result.TotalDuplicateCopies,
            result.Groups.Count,
            ReclaimableSpaceFormatted);
    }

    [RelayCommand(CanExecute = nameof(CanStartCopy))]
    private async Task CopyMissingAsync()
    {
        if (IsAnotherOperationActive("backup copy"))
        {
            return;
        }

        await StartCopyAsync([]);
    }

    private Task StartCopyAsync(IReadOnlyList<string> turnedOffBackups) =>
        RunAsync(run => CopyThenVerifyAsync(run, turnedOffBackups));

    private async Task CopyThenVerifyAsync(OperationRun run, IReadOnlyList<string> turnedOffBackups)
    {
        _operationTexts = _backupCopyTexts;

        if (LastVerificationSummary is null || _lastResults.Count == 0 || Setup.Destinations.Count == 0)
        {
            return;
        }

        List<BackupDestinationViewModel> activeDestinations = GetWantedBackups(turnedOffBackups);
        if (!Setup.CanCopyTo(activeDestinations))
        {
            return;
        }

        List<MediaFile> unprotectedFiles = _lastResults
            .Where(r => !r.IsFullyVerified)
            .Select(r => r.SourceFile)
            .ToList();
        CheckFindings findings = new(LastVerificationSummary.Mode, _lastResults);

        if (unprotectedFiles.Count == 0)
        {
            Notice = new Notice(NoticeSeverity.Warning, "No unprotected files to copy.");
            return;
        }

        Setup.CheckRequiredSpace(unprotectedFiles.Sum(f => f.FileLength));
        _logger.Information(
            "Starting copy of {UnprotectedCount} unprotected files across {DestCount} destinations",
            unprotectedFiles.Count,
            activeDestinations.Count);
        List<string> targetPaths = activeDestinations.Select(d => d.RootPath).ToList();
        Dictionary<string, string> backupNames = Setup.Inputs.Backups
            .DistinctBy(backup => backup.RootPath)
            .ToDictionary(backup => backup.RootPath, backup => backup.Name);

        // The results are kept so a copy that stops can be repeated, but they no longer describe the backups.
        string? earlierReason = InputsChangedReason;
        InputsChangedReason = "A backup copy started after the last verification";
        _changeSinceCopyStart = null;
        Task<BackupCoverage?> preparation = PrepareBackupsAsync(run, turnedOffBackups, StartCopyAsync);
        CopyBatchResult? copied = await run.StepAsync(OperationKind.BackupCopy, async step =>
            await WaitForBackupsAsync(preparation, step).ConfigureAwait(false) is null
                ? null
                : await _mediaCopier.CopyMissingFilesAsync(
                    unprotectedFiles,
                    targetPaths,
                    step.Report<CopyProgressInfo>(report => OperationProgress.From(report, backupNames)),
                    step.CancellationToken,
                    step.PauseToken,
                    findings).ConfigureAwait(false)).ConfigureAwait(true);
        if (copied is null)
        {
            // Nothing was copied, so the copy is not the reason.
            InputsChangedReason = _changeSinceCopyStart ?? earlierReason;
            if (BackupQuestion is not null && LastVerificationSummary is null)
            {
                // The list of files to copy went away with the backup, so the card has to be checked first.
                BackupQuestion = AskToCheckInsteadOfCopying(BackupQuestion);
            }

            return;
        }

        string?[] problems =
        [
            DescribeCopyFailures(copied, activeDestinations, unprotectedFiles.Count),
            DescribeKeptFiles(copied.KeptFiles, backupNames)
        ];
        _copyProblemText = problems.Any(problem => problem is not null)
            ? string.Join(" ", problems.Where(problem => problem is not null))
            : null;

        // The backups are different now, so the old results must not survive if the verification cannot start.
        ClearVerificationResults("Backup copy finished");

        // Runs even after partial failures, so the results show what actually landed.
        await VerifyStepAsync(run, turnedOffBackups).ConfigureAwait(true);
    }

    // Failures are per destination, so each one that missed files is named: a failing secondary stick must not read
    // as if the primary destination received nothing.
    private static string? DescribeCopyFailures(
        CopyBatchResult copied,
        IReadOnlyList<BackupDestinationViewModel> destinations,
        int fileCount)
    {
        if (copied.FailedFileCount == 0)
        {
            _logger.Information(
                "Successfully copied and verified {CopiedCount} unprotected files",
                copied.CopiedCount + copied.SkippedCount);
            return null;
        }

        List<string> shortfalls = new();
        foreach (IGrouping<string, CopyFailure> failures in copied.Failures
            .GroupBy(failure => failure.DestinationRootPath, StringComparer.OrdinalIgnoreCase))
        {
            BackupDestinationViewModel? destination = destinations.FirstOrDefault(d =>
                string.Equals(d.RootPath, failures.Key, StringComparison.OrdinalIgnoreCase));
            string reason = Directory.Exists(failures.Key) ? string.Empty : " (the folder is missing or cannot be reached)";
            shortfalls.Add(
                $"{failures.Count()} of {fileCount} files not copied to '{destination?.Name ?? failures.Key}'{reason}");
        }

        _logger.Warning(
            "Copy finished with {FailedFileCount} of {UnprotectedCount} files not copied to every destination " +
            "({CopiedCount} copied, {SkippedCount} already present): {DestinationShortfalls}",
            copied.FailedFileCount,
            fileCount,
            copied.CopiedCount,
            copied.SkippedCount,
            shortfalls);
        return $"Copy incomplete: {string.Join("; ", shortfalls)}.";
    }

    // The verdict is about the good copies, so without this nobody would hear of the files beside them.
    private static string? DescribeKeptFiles(IReadOnlyList<KeptFile> files, IReadOnlyDictionary<string, string> backupNames)
    {
        if (files.Count == 0)
        {
            return null;
        }

        string firstCopy = Path.GetFileName(files[0].CopyPath);
        if (files.Count == 1)
        {
            return $"{files[0].RelativePath} on '{backupNames[files[0].DestinationRootPath]}' differs from the card and may " +
                $"be damaged. It was kept, and the new copy is next to it as {firstCopy}.";
        }

        IEnumerable<string> counts = files
            .GroupBy(file => file.DestinationRootPath)
            .Select(group => $"{FormatFileCount(group.Count())} on '{backupNames[group.Key]}'");
        return $"{string.Join(" and ", counts)} differ from the card and may be damaged. They were kept, and the new " +
            $"copies are next to them with a number in the name, for example {firstCopy}.";
    }

    [ObservableProperty]
    private string? _lastExportedReportPath;

    public bool HasExportedReport => !string.IsNullOrEmpty(LastExportedReportPath);

    partial void OnLastExportedReportPathChanged(string? value) => OnPropertyChanged(nameof(HasExportedReport));

    [RelayCommand]
    private void OpenLastReport()
    {
        if (!string.IsNullOrEmpty(LastExportedReportPath) && File.Exists(LastExportedReportPath))
        {
            try
            {
                FileOpener.OpenFile(LastExportedReportPath);
                _logger.Information("Opened exported audit report: {Path}", LastExportedReportPath);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to open exported report {Path}", LastExportedReportPath);
                Notice = new Notice(NoticeSeverity.Error, $"Could not open report: {ex.Message}");
            }
        }
    }

    // A report states the verdict of the last verification, so there is none to export once that no longer applies.
    private bool HasReportContent =>
        InputsChangedReason is null &&
        LastVerificationSummary is { } summary && (_lastResults.Count > 0 || summary.UnreadableFolders.Count > 0);

    public bool CanExportReport => HasReportContent && !IsOperationActive;

    [RelayCommand(CanExecute = nameof(CanExportReport))]
    private async Task ExportReportAsync(string format)
    {
        VerificationSummary? summary = LastVerificationSummary;
        IReadOnlyList<VerificationResultItem> results = _lastResults;
        if (IsOperationActive)
        {
            Notice = new Notice(NoticeSeverity.Warning, "Wait for the current operation to finish before exporting a report.");
            return;
        }

        if (summary is null || !HasReportContent)
        {
            Notice = new Notice(NoticeSeverity.Warning, "No verification results available to export.");
            return;
        }

        IReportGenerator generator = format.ToLowerInvariant() switch
        {
            "csv" => new CsvReportGenerator(),
            "json" => new JsonReportGenerator(),
            _ => new HtmlReportGenerator()
        };

        string? outputPath = null;
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
            desktop.MainWindow?.StorageProvider is { } storageProvider)
        {
            FilePickerSaveOptions options = new()
            {
                Title = $"Save {generator.DisplayName}",
                DefaultExtension = generator.FileExtension.TrimStart('.'),
                SuggestedFileName = $"ParityProof_Audit_{DateTime.UtcNow:yyyyMMdd_HHmm}",
                FileTypeChoices = new List<FilePickerFileType>
                {
                    new(generator.DisplayName)
                    {
                        Patterns = new List<string> { $"*{generator.FileExtension}" }
                    }
                }
            };

            IStorageFile? targetFile = await storageProvider.SaveFilePickerAsync(options);
            if (targetFile is null)
            {
                return;
            }

            outputPath = targetFile.Path.LocalPath;
        }

        if (string.IsNullOrEmpty(outputPath))
        {
            string docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(docsDir) || !Directory.Exists(docsDir))
            {
                docsDir = Path.GetTempPath();
            }
            string fileName = $"ParityProof_Audit_{DateTime.UtcNow:yyyyMMdd_HHmm}{generator.FileExtension}";
            outputPath = Path.Combine(docsDir, fileName);
        }

        if (!ReferenceEquals(summary, LastVerificationSummary) || InputsChangedReason is not null)
        {
            Notice = new Notice(
                NoticeSeverity.Warning,
                "Verification results changed before the report was saved. Check again, then export.");
            return;
        }

        await SaveReportAsync(generator, summary, results, outputPath);
    }

    internal async Task SaveReportAsync(
        IReportGenerator generator,
        VerificationSummary summary,
        IReadOnlyList<VerificationResultItem> results,
        string outputPath)
    {
        Notice? previousNotice = Notice;
        try
        {
            await generator.GenerateReportAsync(summary, results, outputPath);
            LastExportedReportPath = outputPath;
            _logger.Information("Audit report exported successfully to {OutputPath}", outputPath);

            // An operation can start and fail while the report is written. That matters more than this message.
            if (Notice is null or { Severity: NoticeSeverity.Info } || ReferenceEquals(Notice, previousNotice))
            {
                Notice = new Notice(
                    NoticeSeverity.Info,
                    $"Audit report exported to: {outputPath}",
                    "Open report",
                    OpenLastReportCommand);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to export audit report to {OutputPath}", outputPath);
            Notice = new Notice(NoticeSeverity.Error, $"Export failed: {ex.Message}");
        }
    }

    private static string FormatBytes(long bytes)
    {
        return bytes switch
        {
            >= 1024L * 1024 * 1024 => $"{(bytes / (1024.0 * 1024 * 1024)):F2} GB",
            >= 1024L * 1024 => $"{(bytes / (1024.0 * 1024)):F1} MB",
            >= 1024L => $"{(bytes / 1024.0):F0} KB",
            _ => $"{bytes} B"
        };
    }

    public static string FormatScanMode(VerificationMode mode) => mode switch
    {
        VerificationMode.SuperFast => "Super-Fast",
        VerificationMode.Quick => "Quick",
        VerificationMode.Deep => "Deep Probe",
        VerificationMode.Full => "Full",
        _ => mode.ToString()
    };

    public void Dispose()
    {
        _searchDebounceTimer?.Stop();
        Setup.Dispose();
        Inspector.Dispose();
    }
}
