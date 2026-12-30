using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParityProof.App.Operations;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Core.Utils;
using ParityProof.Engine.Cache;
using ParityProof.Engine.IO;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Reporting;
using ParityProof.Engine.Transfer;
using ParityProof.Platform;
using ParityProof.Platform.Common;
using Serilog;

namespace ParityProof.App.ViewModels;

public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    private static readonly ILogger _logger = AppLogger.ForContext<MainViewModel>();

    // Banner fills. White text on each must stay at 4.5:1 or better (SafetyBannerContrastTests).
    private const string COLOR_SAFE = "#047857"; // Emerald
    private const string COLOR_PARTIAL = "#B45309"; // Amber
    private const string COLOR_UNSAFE = "#BE123C"; // Rose
    private const string COLOR_IDLE = "#2563EB"; // Blue
    private const string COLOR_RUNNING = "#0369A1"; // Sky
    private const string COLOR_ATTENTION = "#B45309"; // Amber
    private const string COLOR_NO_MEDIA = "#64748B"; // Slate
    private const string COLOR_CANCELLING = "#7F1D1D"; // Dark red

    private static readonly OperationTexts _verificationTexts = new(
        Kind: OperationKind.Verification,
        RunningHeadline: "Verification in progress",
        RunningColor: COLOR_RUNNING,
        PausedHeadline: "Verification paused",
        PausedStatusText: "Operation paused.",
        Title: "MEDIA VERIFICATION",
        AccentColor: "#38BDF8",
        StartStatusText: "Scanning source and destination directories...",
        StartPhase: "Scanning Source Directory...",
        StartFileDetail: "Traversing file tree...",
        StartBatchSummary: "Scanning directory...",
        StartFilesCounter: "0 found",
        StartThroughput: "0.0 MB/s",
        FolderPrefix: "Traversing: ",
        CancelledMessage: "Verification cancelled by user.",
        FailedMessagePrefix: "Verification failed: ");

    private static readonly OperationTexts _duplicateScanTexts = new(
        Kind: OperationKind.DuplicateScan,
        RunningHeadline: "Duplicate scan in progress",
        RunningColor: COLOR_ATTENTION,
        PausedHeadline: "Duplicate scan paused",
        PausedStatusText: "Operation paused.",
        Title: "DUPLICATE STORAGE AUDIT",
        AccentColor: "#F59E0B",
        StartStatusText: "Scanning destination directories for duplicate media...",
        StartPhase: "Scanning Destination Directories...",
        StartFileDetail: "Traversing destination file trees...",
        StartBatchSummary: "Scanning destinations...",
        StartFilesCounter: "0 files",
        StartThroughput: "-- MB/s",
        FolderPrefix: string.Empty,
        CancelledMessage: "Duplicate scan cancelled by user.",
        FailedMessagePrefix: "Duplicate scan failed: ");

    // The number of files is only known once a copy starts, so each run fills in its own counter.
    private static readonly OperationTexts _backupCopyTexts = new(
        Kind: OperationKind.BackupCopy,
        RunningHeadline: "Backup copy in progress",
        RunningColor: COLOR_RUNNING,
        PausedHeadline: "Backup copy paused",
        PausedStatusText: "Copy paused at file boundary.",
        Title: "BACKUP COPY TRANSFER",
        AccentColor: "#F59E0B",
        StartStatusText: "Transferring unprotected media files...",
        StartPhase: "Starting copy transfer...",
        StartFileDetail: "Preparing file streams...",
        StartBatchSummary: "0% (0 / 0)",
        StartFilesCounter: "0 / 0",
        StartThroughput: "-- MB/s",
        FolderPrefix: string.Empty,
        CancelledMessage: "File copy cancelled by user.",
        FailedMessagePrefix: "Backup copy failed: ");

    private readonly IVerificationEngine _verificationEngine;
    private readonly IMediaCopier _mediaCopier;
    private readonly IDriveDetector _driveDetector;
    private readonly SqliteIndexCache _indexCache;
    private readonly DuplicateScan _duplicateScan;
    private readonly object _driveActivitiesLock = new();
    private readonly OperationSession _session = new();

    private IReadOnlyList<VerificationResultItem> _lastResults = Array.Empty<VerificationResultItem>();
    private int _verificationInputsVersion;
    private int _operationInputsVersion;
    private OperationSnapshot _shownOperation = OperationSnapshot.Idle;

    // Every run sets this before anything else, because a failure before its first step has no kind in the snapshot.
    private OperationTexts _operationTexts = _verificationTexts;

    // Belongs to the run that is active. Shown at its end, whatever becomes of the verification after the copy.
    private string? _copyFailureText;

    private sealed record OperationTexts(
        OperationKind Kind,
        string RunningHeadline,
        string RunningColor,
        string PausedHeadline,
        string PausedStatusText,
        string Title,
        string AccentColor,
        string StartStatusText,
        string StartPhase,
        string StartFileDetail,
        string StartBatchSummary,
        string StartFilesCounter,
        string StartThroughput,
        string FolderPrefix,
        string CancelledMessage,
        string FailedMessagePrefix);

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
    private string _sourcePath = string.Empty;

    partial void OnSourcePathChanged(string value)
    {
        if (LastVerificationSummary is not null && IsSamePath(value, LastVerificationSummary.SourcePath))
        {
            return;
        }

        InvalidateVerificationResults("Source path changed");
    }

    private int _destinationSequence = 0;
    private readonly List<BackupDestinationViewModel> _observedDestinations = new();

    [ObservableProperty]
    private ObservableCollection<BackupDestinationViewModel> _destinations = new();

    [ObservableProperty]
    private VerificationMode _selectedMode = VerificationMode.Quick;

    public IReadOnlyList<VerificationModeOption> ModeOptions => VerificationModeOption.All;

    [ObservableProperty]
    private string _displayedScanMode = "Quick";

    partial void OnSelectedModeChanged(VerificationMode value)
    {
        InvalidateVerificationResults("Verification mode changed");
        DisplayedScanMode = FormatScanMode(value);
    }

    [ObservableProperty]
    private bool _scanDuplicatesDuringVerification;

    [ObservableProperty]
    private ObservableCollection<FilterPreset> _filterPresets = new()
    {
        FilterPreset.PhotosOnly,
        FilterPreset.PhotosAndVideos,
        FilterPreset.AllCameraMediaWithSidecars
    };

    [ObservableProperty]
    private FilterPreset _selectedPreset;

    partial void OnSelectedPresetChanged(FilterPreset value)
    {
        InvalidateVerificationResults("Filter preset changed");
    }

    public string CancelConfirmationMessage => _operationTexts.Kind == OperationKind.BackupCopy
        ? "Any partial file transfer will be safely removed."
        : "Verification progress will stop immediately.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartOperation))]
    [NotifyPropertyChangedFor(nameof(CanStartCopy))]
    [NotifyPropertyChangedFor(nameof(BannerColor))]
    [NotifyCanExecuteChangedFor(nameof(ExportReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScanDuplicatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyMissingCommand))]
    private bool _isOperationActive;

    [ObservableProperty]
    private bool _isPausing;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    private bool _isCancelling;

    [ObservableProperty]
    private bool _showCancelConfirmation;

    [ObservableProperty]
    private string _operationTitle = "OPERATION STATUS";

    [ObservableProperty]
    private string _operationAccentColor = "#3B82F6";

    [ObservableProperty]
    private string _stateBadgeText = "IDLE";

    [ObservableProperty]
    private string _stateBadgeBackground = "#1E293B";

    [ObservableProperty]
    private string _stateBadgeForeground = "#94A3B8";

    [ObservableProperty]
    private string _currentFileDetailText = "No active background operation.";

    [ObservableProperty]
    private double _batchProgressPercentage;

    [ObservableProperty]
    private bool _isBatchIndeterminate;

    [ObservableProperty]
    private string _batchProgressSummaryText = "Waiting for operation...";

    [ObservableProperty]
    private bool _hasCurrentFileProgress;

    [ObservableProperty]
    private double _currentFileProgressPercentage;

    [ObservableProperty]
    private string _currentFileLabelText = "Current File";

    [ObservableProperty]
    private string _currentFileProgressText = string.Empty;

    [ObservableProperty]
    private string _throughputText = "0.0 MB/s";

    [ObservableProperty]
    private string _etaText = "--:--";

    [ObservableProperty]
    private string _filesCounterText = "0 files";

    [ObservableProperty]
    private string _pauseResumeButtonText = "⏸ PAUSE";

    [ObservableProperty]
    private string _pauseResumeButtonBackground = "#334155";

    [ObservableProperty]
    private bool _canPauseResume;

    // What is running. The window shows these in place of the verdict while an operation is active.
    [ObservableProperty]
    private string _operationHeadline = string.Empty;

    [ObservableProperty]
    private string _operationStatusText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BannerColor))]
    private string _operationColor = COLOR_IDLE;

    [ObservableProperty]
    private string _currentProgressPhase = string.Empty;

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

    public string BannerColor => IsOperationActive ? OperationColor : GetVerdictColor(Verdict.Kind);

    private void NotifyVerdictChanged()
    {
        OnPropertyChanged(nameof(Verdict));
        OnPropertyChanged(nameof(BannerColor));
    }

    private static string GetVerdictColor(SafetyVerdictKind kind) => kind switch
    {
        SafetyVerdictKind.Safe => COLOR_SAFE,
        SafetyVerdictKind.Partial or SafetyVerdictKind.NotFullyChecked => COLOR_PARTIAL,
        SafetyVerdictKind.Unsafe => COLOR_UNSAFE,
        SafetyVerdictKind.NoMedia => COLOR_NO_MEDIA,
        _ => COLOR_IDLE
    };

    [RelayCommand]
    private void DismissNotice()
    {
        Notice = null;
    }

    [ObservableProperty]
    private int _totalFiles;

    [ObservableProperty]
    private string _totalSizeFormatted = "0.0 GB";

    [ObservableProperty]
    private int _verifiedCount;

    [ObservableProperty]
    private int _missingCount;

    [ObservableProperty]
    private int _partialCount;

    [ObservableProperty]
    private int _corruptCount;

    [ObservableProperty]
    private string _durationFormatted = "--:--";

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _activeTab = "All";

    [ObservableProperty]
    private bool _isDuplicatesTabActive;

    [ObservableProperty]
    private bool _hasResults;

    // Missing, partially verified and corrupt files: everything Copy to Backup would transfer.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnprotectedFiles))]
    [NotifyPropertyChangedFor(nameof(CanStartCopy))]
    [NotifyPropertyChangedFor(nameof(CopyToBackupButtonText))]
    [NotifyCanExecuteChangedFor(nameof(CopyMissingCommand))]
    private int _unprotectedFileCount;

    public bool HasUnprotectedFiles => UnprotectedFileCount > 0;

    public string CopyToBackupButtonText => UnprotectedFileCount == 1
        ? "COPY TO BACKUP (1 FILE)"
        : $"COPY TO BACKUP ({UnprotectedFileCount} FILES)";

    [ObservableProperty]
    private string _reclaimableSpaceFormatted = "0 B";

    [ObservableProperty]
    private int _duplicateFilesCount;

    [ObservableProperty]
    private int _crossDestinationRedundantCount;

    [ObservableProperty]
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
        OnPropertyChanged(nameof(AreDuplicateGroupsHiddenByFilter));
        OnPropertyChanged(nameof(DuplicateMessage));
        OnPropertyChanged(nameof(DuplicateMessageDetail));
    }

    [ObservableProperty]
    private string _duplicateFilterMode = "All";

    partial void OnDuplicateFilterModeChanged(string value)
    {
        ApplyFilter();
    }

    [RelayCommand]
    private void ClearDuplicateFilters()
    {
        SearchText = string.Empty;
        DuplicateFilterMode = "All";
        ApplyFilter();
    }

    public ObservableCollection<DriveActivityViewModel> DriveActivities { get; } = new();

    [ObservableProperty]
    private bool _hasDriveActivity;

    public bool CanStartOperation => !IsOperationActive;
    public bool CanStartCopy => HasUnprotectedFiles && !IsOperationActive;

    public ObservableRangeCollection<MediaItemViewModel> AllItems { get; } = new();
    public ObservableRangeCollection<MediaItemViewModel> FilteredItems { get; } = new();
    public ObservableRangeCollection<DuplicateGroupViewModel> AllDuplicateGroups { get; } = new();
    public ObservableRangeCollection<DuplicateGroupViewModel> FilteredDuplicateGroups { get; } = new();

    [ObservableProperty]
    private MediaItemViewModel? _selectedMediaItem;

    partial void OnSelectedMediaItemChanged(MediaItemViewModel? value)
    {
        if (value is null)
        {
            IsInspectorOpen = false;
            InspectorThumbnail?.Dispose();
            InspectorThumbnail = null;
            InspectorMetadata = ExifMetadataInfo.Empty;
        }
        else
        {
            IsInspectorOpen = true;
            _ = LoadInspectorDetailsAsync(value);
        }
    }

    [ObservableProperty]
    private bool _isInspectorOpen;

    partial void OnIsInspectorOpenChanged(bool value)
    {
        if (value && SelectedMediaItem is not null && InspectorThumbnail is null && !IsLoadingThumbnail)
        {
            _ = LoadInspectorDetailsAsync(SelectedMediaItem);
        }
    }

    [ObservableProperty]
    private double _sidebarWidth = 340;

    [ObservableProperty]
    private double _inspectorWidth = 360;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoPreview))]
    private Bitmap? _inspectorThumbnail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoPreview))]
    private bool _isLoadingThumbnail;

    public bool HasNoPreview => !IsLoadingThumbnail && InspectorThumbnail is null;

    [ObservableProperty]
    private ExifMetadataInfo _inspectorMetadata = ExifMetadataInfo.Empty;

    private CancellationTokenSource? _thumbnailCts;

    private async Task LoadInspectorDetailsAsync(MediaItemViewModel item)
    {
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = new CancellationTokenSource();
        CancellationToken ct = _thumbnailCts.Token;

        IsLoadingThumbnail = true;
        InspectorThumbnail?.Dispose();
        InspectorThumbnail = null;
        InspectorMetadata = ExifMetadataInfo.Empty;

        string filePath = item.FullPath;

        try
        {
            ExifMetadataInfo metadata = await Task.Run(
                () => ExifMetadataExtractor.ExtractMetadata(filePath),
                ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested)
            {
                return;
            }

            InspectorMetadata = metadata;

            byte[]? thumbBytes = await Task.Run(
                () => ExifMetadataExtractor.ExtractThumbnailBytes(filePath),
                ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (thumbBytes is not null && thumbBytes.Length > 0)
            {
                try
                {
                    using MemoryStream ms = new(thumbBytes);
                    Bitmap bitmap = Bitmap.DecodeToWidth(ms, 360);
                    if (ct.IsCancellationRequested)
                    {
                        bitmap.Dispose();
                        return;
                    }

                    InspectorThumbnail = bitmap;
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Embedded EXIF thumbnail decoding failed for {FilePath}; falling back to full stream decoding", filePath);
                }
            }

            if (InspectorThumbnail is null && !ct.IsCancellationRequested)
            {
                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".tif" or ".tiff")
                {
                    Bitmap? streamedBitmap = await Task.Run(() =>
                    {
                        try
                        {
                            using FileStream fs = new(
                                filePath,
                                FileMode.Open,
                                FileAccess.Read,
                                FileShare.ReadWrite | FileShare.Delete,
                                4096,
                                FileOptions.SequentialScan);
                            return Bitmap.DecodeToWidth(fs, 360);
                        }
                        catch (Exception ex)
                        {
                            _logger.Debug(ex, "Direct stream image decoding failed for {FilePath}", filePath);
                            return null;
                        }
                    }, ct).ConfigureAwait(true);

                    if (ct.IsCancellationRequested)
                    {
                        streamedBitmap?.Dispose();
                        return;
                    }

                    InspectorThumbnail = streamedBitmap;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected cancellation when user selects a different file
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load thumbnail preview for {FilePath}", filePath);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoadingThumbnail = false;
            }
        }
    }

    [RelayCommand]
    private void CloseInspector()
    {
        IsInspectorOpen = false;
    }

    [RelayCommand]
    private void ToggleInspector()
    {
        IsInspectorOpen = !IsInspectorOpen;
    }

    [ObservableProperty]
    private bool _showTypeColumn = true;

    [ObservableProperty]
    private bool _showFileColumn = true;

    [ObservableProperty]
    private bool _showFormatColumn = true;

    [ObservableProperty]
    private bool _showSizeColumn = true;

    [ObservableProperty]
    private bool _showStatusColumn = true;

    [ObservableProperty]
    private bool _showDestinationsColumn = true;

    [ObservableProperty]
    private bool _showRelativePathColumn = true;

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

    public MainViewModel()
        : this(new SqliteIndexCache(), DriveDetectorFactory.Create())
    {
    }

    internal MainViewModel(
        IVerificationEngine verificationEngine,
        IDuplicateAnalyzer duplicateAnalyzer,
        IMediaCopier mediaCopier)
        : this()
    {
        _verificationEngine = verificationEngine;
        _duplicateScan = new DuplicateScan(duplicateAnalyzer);
        _mediaCopier = mediaCopier;
    }

    internal MainViewModel(
        IVerificationEngine verificationEngine,
        IDuplicateAnalyzer duplicateAnalyzer,
        SqliteIndexCache indexCache,
        IDriveDetector driveDetector)
        : this(indexCache, driveDetector)
    {
        _verificationEngine = verificationEngine;
        _duplicateScan = new DuplicateScan(duplicateAnalyzer);
    }

    private MainViewModel(SqliteIndexCache indexCache, IDriveDetector driveDetector)
    {
        _selectedPreset = FilterPresets[0];

        _indexCache = indexCache;
        DuplicateAnalyzer duplicateAnalyzer = new(_indexCache);
        _duplicateScan = new DuplicateScan(duplicateAnalyzer);
        _verificationEngine = new MultiDestinationVerifier(_indexCache, duplicateAnalyzer);
        _mediaCopier = new MediaCopier();

        Destinations.CollectionChanged += OnDestinationsCollectionChanged;

        _driveDetector = driveDetector;
        _driveDetector.DriveChanged += OnDriveChanged;
        _driveDetector.Start();

        _session.Changed += OnOperationChanged;
    }

    private void OnDriveChanged(object? sender, DriveNotificationEventArgs e)
    {
        Dispatcher.UIThread.Post(() => ApplyDriveNotification(e));
    }

    internal void ApplyDriveNotification(DriveNotificationEventArgs e)
    {
        // A card swapped at the same mount path keeps SourcePath unchanged, so the drive event itself
        // must retire any verdict (finished or in flight) for media on that drive.
        bool affectsSource = IsSameOrUnderPath(LastVerificationSummary?.SourcePath, e.DrivePath) ||
            IsSameOrUnderPath(SourcePath, e.DrivePath);

        if (e.EventType == DriveEventType.Inserted)
        {
            if (affectsSource)
            {
                InvalidateVerificationResults("Source drive was remounted");
            }

            if (string.IsNullOrEmpty(SourcePath))
            {
                SourcePath = e.DrivePath;
            }

            ShowDriveNotice($"Removable media detected: {e.VolumeLabel} ({e.DrivePath})");
        }
        else if (e.EventType == DriveEventType.Removed)
        {
            if (affectsSource)
            {
                InvalidateVerificationResults("Source drive was removed");
            }

            if (string.Equals(SourcePath, e.DrivePath, StringComparison.OrdinalIgnoreCase))
            {
                SourcePath = string.Empty;
            }

            ShowDriveNotice($"Drive removed: {e.DrivePath}");
        }
    }

    private void ShowInputProblem(string message) =>
        Notice = new Notice(NoticeSeverity.Warning, message) { IsInputProblem = true };

    // The user did not ask for this one, so it must not take away a problem they may not have read yet.
    private void ShowDriveNotice(string message)
    {
        if (Notice is null or { Severity: NoticeSeverity.Info })
        {
            Notice = new Notice(NoticeSeverity.Info, message);
        }
    }

    private void InvalidateVerificationResults(string reason)
    {
        _verificationInputsVersion++;
        if (Notice is { IsInputProblem: true })
        {
            Notice = null;
        }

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

        DurationFormatted = "--:--";

        // "No duplicates found" or a link to the exported report would describe results that are gone.
        if (Notice is { Severity: NoticeSeverity.Info })
        {
            Notice = null;
        }
    }

    private bool ClearVerificationResults(string reason)
    {
        bool hadResults = LastVerificationSummary is not null || AllItems.Count > 0 ||
            _duplicateOutcome != DuplicateState.NotScanned;

        LastVerificationSummary = null;
        _lastResults = Array.Empty<VerificationResultItem>();
        ExportReportCommand.NotifyCanExecuteChanged();
        LastExportedReportPath = null;

        SelectedMediaItem = null;
        AllItems.Clear();
        FilteredItems.Clear();
        ClearDuplicateResults();

        TotalFiles = 0;
        TotalSizeFormatted = "0.0 GB";
        VerifiedCount = 0;
        PartialCount = 0;
        MissingCount = 0;
        CorruptCount = 0;
        HasResults = false;
        UnprotectedFileCount = 0;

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

    private static string CanonicalizePath(string path) =>
        Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool TryCanonicalizePath(string? path, out string canonicalPath)
    {
        canonicalPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            canonicalPath = CanonicalizePath(path);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to canonicalize path {Path}", path);
            return false;
        }
    }

    private static bool IsSamePath(string? left, string? right)
    {
        // Case-sensitive on purpose: on a case-sensitive volume a case-only difference is another folder,
        // so an ambiguous match errs toward re-verification.
        return TryCanonicalizePath(left, out string canonicalLeft) &&
            TryCanonicalizePath(right, out string canonicalRight) &&
            string.Equals(canonicalLeft, canonicalRight, StringComparison.Ordinal);
    }

    private static bool IsSameOrUnderPath(string? path, string rootPath)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        // Paths that cannot be resolved are treated as affected so the verdict errs toward re-verification.
        if (!TryCanonicalizePath(path, out string canonicalPath) ||
            !TryCanonicalizePath(rootPath, out string canonicalRoot))
        {
            return true;
        }

        return string.Equals(canonicalPath, canonicalRoot, StringComparison.OrdinalIgnoreCase) ||
            canonicalPath.StartsWith(canonicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private DispatcherTimer? _searchDebounceTimer;

    partial void OnSearchTextChanged(string value)
    {
        if (_searchDebounceTimer is null)
        {
            _searchDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _searchDebounceTimer.Tick += (s, e) =>
            {
                _searchDebounceTimer.Stop();
                ApplyFilter();
            };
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
        ApplyFilter();
    }

    [RelayCommand]
    public void ApplyFilter()
    {
        string filter = SearchText.Trim();

        List<MediaItemViewModel> matchedItems = new();
        foreach (MediaItemViewModel item in AllItems)
        {
            bool matchesTab = ActiveTab switch
            {
                "Verified" => item.OverallStatus == FileOverallStatus.Verified,
                "Missing" => item.OverallStatus == FileOverallStatus.Missing,
                "Partial" => item.OverallStatus == FileOverallStatus.Partial,
                "Corrupt" => item.OverallStatus == FileOverallStatus.Corrupt,
                _ => true
            };

            if (!matchesTab)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(filter) &&
                !item.RelativePath.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            matchedItems.Add(item);
        }

        FilteredItems.ReplaceAll(matchedItems);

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

    public static bool TryValidateSourceAndDestinationPaths(
        string? sourcePath,
        string? destinationPath,
        out string validationError)
    {
        validationError = string.Empty;
        if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(destinationPath))
        {
            return true;
        }

        string canonicalSource;
        string canonicalDest;
        try
        {
            canonicalSource = CanonicalizePath(sourcePath);
            canonicalDest = CanonicalizePath(destinationPath);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to canonicalize path for validation: source {SourcePath}, dest {DestPath}", sourcePath, destinationPath);
            validationError = $"Invalid path format: {ex.Message}";
            return false;
        }

        if (string.Equals(canonicalSource, canonicalDest, StringComparison.OrdinalIgnoreCase))
        {
            validationError = "Destination path cannot be identical to the source storage path.";
            return false;
        }

        string sourceWithSlash = canonicalSource + Path.DirectorySeparatorChar;
        if (canonicalDest.StartsWith(sourceWithSlash, StringComparison.OrdinalIgnoreCase))
        {
            validationError = "Destination path cannot be located inside the source storage path.";
            return false;
        }

        return true;
    }

    [RelayCommand]
    public void AddDestination(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string trimmed = path.Trim();
        if (!TryValidateSourceAndDestinationPaths(SourcePath, trimmed, out string validationError))
        {
            ShowInputProblem(validationError);
            return;
        }

        string canonicalDest;
        try
        {
            canonicalDest = CanonicalizePath(trimmed);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to resolve full path for destination {Path}", trimmed);
            ShowInputProblem($"Invalid path: {ex.Message}");
            return;
        }

        bool isDuplicate = Destinations.Any(d =>
            TryCanonicalizePath(d.RootPath, out string existingDest) &&
            string.Equals(existingDest, canonicalDest, StringComparison.OrdinalIgnoreCase));

        if (isDuplicate)
        {
            ShowInputProblem("Destination path has already been added.");
            return;
        }

        int seq = Interlocked.Increment(ref _destinationSequence);
        string id = $"dest_{seq}";
        while (Destinations.Any(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)))
        {
            seq = Interlocked.Increment(ref _destinationSequence);
            id = $"dest_{seq}";
        }
        string name = Path.GetFileName(trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(name))
        {
            name = trimmed;
        }

        Destinations.Add(new BackupDestinationViewModel(id, name, trimmed));
    }

    [RelayCommand]
    private void RemoveDestination(BackupDestinationViewModel dest)
    {
        Destinations.Remove(dest);
    }

    private void OnDestinationsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Resubscribe from the live collection: a Reset (Clear) event carries no OldItems to unsubscribe.
        foreach (BackupDestinationViewModel dest in _observedDestinations)
        {
            dest.PropertyChanged -= OnDestinationPropertyChanged;
        }

        _observedDestinations.Clear();
        _observedDestinations.AddRange(Destinations);

        foreach (BackupDestinationViewModel dest in _observedDestinations)
        {
            dest.PropertyChanged += OnDestinationPropertyChanged;
        }

        InvalidateVerificationResults("Backup destinations changed");
    }

    private void OnDestinationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BackupDestinationViewModel.IsEnabled) or
            nameof(BackupDestinationViewModel.RootPath))
        {
            InvalidateVerificationResults("Backup destination settings changed");
        }
    }

    [RelayCommand]
    private void RequestPauseResume()
    {
        _session.TogglePause();
    }

    private void ShowPausingState()
    {
        IsPausing = true;
        CanPauseResume = false;
        PauseResumeButtonText = "⏳ PAUSING...";
        StateBadgeText = "PAUSING...";
        StateBadgeBackground = "#78350F";
        StateBadgeForeground = "#FBBF24";
        OperationStatusText = "Pausing operation...";
    }

    private void ShowResumedState()
    {
        IsPaused = false;
        IsPausing = false;
        CanPauseResume = true;
        PauseResumeButtonText = "⏸ PAUSE";
        PauseResumeButtonBackground = "#D97706";
        ApplyRunningUiState("Operation resumed.");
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

    private void ShowCancellingState()
    {
        // Set first, so the window can tell a confirmed cancel from a dismissed question.
        IsCancelling = true;
        ShowCancelConfirmation = false;
        CanPauseResume = false;
        StateBadgeText = "CANCELLING...";
        StateBadgeBackground = "#7F1D1D";
        StateBadgeForeground = "#F87171";
        OperationHeadline = "Cancelling...";
        OperationColor = COLOR_CANCELLING;
        OperationStatusText = "Cancelling operation and cleaning up...";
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
            OperationTitle);
        return true;
    }

    private void ShowPausedState()
    {
        IsPausing = false;
        IsPaused = true;
        CanPauseResume = true;
        PauseResumeButtonText = "▶ RESUME";
        PauseResumeButtonBackground = "#059669";
        StateBadgeText = "PAUSED";
        StateBadgeBackground = "#78350F";
        StateBadgeForeground = "#FBBF24";
        OperationHeadline = _operationTexts.PausedHeadline;
        OperationColor = COLOR_ATTENTION;
        OperationStatusText = _operationTexts.PausedStatusText;
    }

    private void ApplyRunningUiState(string statusText)
    {
        // A property changed handler can pause or cancel while the start of a step is still being shown.
        if (IsPausing || IsPaused || IsCancelling)
        {
            return;
        }

        StateBadgeText = "RUNNING";
        StateBadgeBackground = "#064E3B";
        StateBadgeForeground = "#10B981";
        OperationHeadline = _operationTexts.RunningHeadline;
        OperationColor = _operationTexts.RunningColor;
        OperationStatusText = statusText;
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task VerifyAsync()
    {
        if (IsAnotherOperationActive("verification"))
        {
            return;
        }

        await _session.RunAsync(VerifyStepAsync);
    }

    private async Task VerifyStepAsync(OperationRun run)
    {
        _operationTexts = _verificationTexts;

        string trimmedSource = SourcePath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedSource))
        {
            ShowInputProblem("Please select a valid source directory.");
            return;
        }

        if (!Directory.Exists(trimmedSource))
        {
            InvalidateVerificationResults("Source directory not found");
            ShowInputProblem($"Source directory not found: {trimmedSource}");
            return;
        }

        if (Destinations.Count == 0)
        {
            ShowInputProblem("Please add at least one backup destination.");
            return;
        }

        foreach (BackupDestinationViewModel dest in Destinations.Where(d => d.IsEnabled))
        {
            if (!TryValidateSourceAndDestinationPaths(trimmedSource, dest.RootPath, out string validationError))
            {
                ShowInputProblem($"Destination '{dest.Name}' conflict: {validationError}");
                return;
            }
        }

        SourcePath = trimmedSource;

        List<BackupDestination> destinationModels = Destinations
            .Where(d => d.IsEnabled)
            .Select(d => d.ToModel())
            .ToList();
        VerificationMode mode = SelectedMode;
        FilterPreset preset = SelectedPreset;
        bool scanDuplicates = ScanDuplicatesDuringVerification;
        _operationInputsVersion = _verificationInputsVersion;

        _logger.Information(
            "Starting verification for source {SourcePath} with {DestCount} destinations in {Mode} mode",
            trimmedSource,
            destinationModels.Count,
            mode);

        // Retire the previous verdict before the first await so a cancelled or failed run cannot leave it behind.
        InputsChangedReason = null;
        ClearVerificationResults("New verification started");
        DisplayedScanMode = FormatScanMode(mode);

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results, int connectedBackupCount) =
            await run.StepAsync(OperationKind.Verification, async step =>
            {
                (VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results) verified =
                    await _verificationEngine.VerifyAsync(
                        trimmedSource,
                        destinationModels,
                        mode,
                        preset,
                        step.Report<VerificationProgress>(OperationProgress.From),
                        step.CancellationToken,
                        step.PauseToken,
                        scanDuplicates).ConfigureAwait(false);
                int connectedBackups = scanDuplicates
                    ? await CountConnectedBackupsAsync(destinationModels).ConfigureAwait(false)
                    : 0;
                return (verified.Summary, verified.Results, connectedBackups);
            }).ConfigureAwait(true);

        // Nothing may be awaited from here on: the inputs could change between this check and the end of the run.
        if (HaveInputsChangedSinceStart)
        {
            _logger.Warning(
                "Discarding verification results for {SourcePath}: inputs changed during the run",
                trimmedSource);
            Notice = new Notice(
                NoticeSeverity.Warning,
                "Inputs changed during verification. Results were discarded; verify again before formatting.");
            return;
        }

        ApplyVerificationResults(summary, results, scanDuplicates, connectedBackupCount, destinationModels.Count);
    }

    private void ApplyVerificationResults(
        VerificationSummary summary,
        IReadOnlyList<VerificationResultItem> results,
        bool scannedDuplicates,
        int connectedBackupCount,
        int backupCount)
    {
        LastVerificationSummary = summary;
        _lastResults = results;
        ExportReportCommand.NotifyCanExecuteChanged();

        TotalFiles = summary.TotalFiles;
        TotalSizeFormatted = $"{(summary.TotalBytes / (1024.0 * 1024.0 * 1024.0)):F2} GB";
        VerifiedCount = summary.FullyVerifiedFiles;
        PartialCount = summary.PartiallyVerifiedFiles;
        MissingCount = summary.MissingFiles;
        CorruptCount = summary.CorruptFiles;
        DisplayedScanMode = FormatScanMode(summary.Mode);

        Dictionary<string, string> destNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (BackupDestinationViewModel dest in Destinations)
        {
            if (!string.IsNullOrWhiteSpace(dest.Id) && !string.IsNullOrWhiteSpace(dest.Name))
            {
                destNames[dest.Id] = dest.Name;
            }
        }

        List<MediaItemViewModel> newItems = new(results.Count);
        foreach (VerificationResultItem item in results)
        {
            newItems.Add(new MediaItemViewModel(item, destNames));
        }
        AllItems.ReplaceAll(newItems);

        if (scannedDuplicates)
        {
            ApplyDuplicateResult(
                summary.DuplicateAnalysis ?? DuplicateAnalysisResult.Empty,
                hasSourceMedia: summary.TotalFiles > 0,
                connectedBackupCount,
                backupCount);

            if (!HasDuplicateScanResult)
            {
                LastVerificationSummary = summary with { DuplicateAnalysis = null };
            }
        }

        HasResults = true;
        UnprotectedFileCount = summary.MissingFiles + summary.PartiallyVerifiedFiles + summary.CorruptFiles;

        OperationTitle = "VERIFICATION COMPLETE";
        OperationAccentColor = GetVerdictColor(Verdict.Kind);
        StateBadgeText = "FINISHED";
        StateBadgeBackground = "#064E3B";
        StateBadgeForeground = "#10B981";
        BatchProgressPercentage = 100.0;
        BatchProgressSummaryText = $"100% ({summary.TotalFiles} / {summary.TotalFiles})";

        ApplyFilter();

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

        foreach (BackupDestinationViewModel dest in Destinations)
        {
            dest.RefreshCapacity();
            if (HasUnprotectedFiles)
            {
                dest.CheckRequiredSpace(unprotectedBytes);
            }
        }
    }

    // Everything the window shows about an operation run by the session is set here.
    private void OnOperationChanged(OperationSnapshot snapshot)
    {
        OperationSnapshot previous = _shownOperation;
        _shownOperation = snapshot;

        if (!snapshot.IsActive)
        {
            ShowOperationEnd(snapshot);
            return;
        }

        if (!previous.IsActive)
        {
            Notice = null;
        }

        bool isNewStep = !previous.IsActive || snapshot.Kind != previous.Kind;
        bool isNewState = isNewStep || snapshot.State != previous.State;
        bool isNewReport = !isNewStep && !ReferenceEquals(snapshot.Progress, previous.Progress);

        if (isNewStep)
        {
            ShowStepStart();
        }
        else if (snapshot.Elapsed != previous.Elapsed)
        {
            DurationFormatted = $"{snapshot.Elapsed.TotalSeconds:F1}s";
        }

        if (isNewReport)
        {
            ShowOperationProgress(snapshot.Progress);
        }

        if (!isNewStep && !ReferenceEquals(snapshot.Drives, previous.Drives))
        {
            ShowDriveReadings(snapshot.Drives);
        }

        switch (snapshot.State)
        {
            case OperationState.Running when previous.State == OperationState.Paused:
                ShowResumedState();
                break;
            case OperationState.Running when isNewReport && !snapshot.Progress.IsPaused:
                ApplyRunningUiState(GetProgressStatus(snapshot.Progress));
                break;
            case OperationState.Pausing when isNewState:
                ShowPausingState();
                break;
            case OperationState.Paused when isNewState || (isNewReport && snapshot.Progress.IsPaused):
                ShowPausedState();
                break;
            case OperationState.Cancelling when isNewState:
                ShowCancellingState();
                break;
        }
    }

    // The cancel question is left alone: it is about the whole run, so it stays open when the next step starts.
    private void ShowStepStart()
    {
        IsOperationActive = true;
        IsBatchIndeterminate = _operationTexts.Kind != OperationKind.BackupCopy;
        IsPausing = false;
        IsPaused = false;
        IsCancelling = false;
        OnPropertyChanged(nameof(CancelConfirmationMessage));
        CanPauseResume = true;
        OperationTitle = _operationTexts.Title;
        OperationAccentColor = _operationTexts.AccentColor;
        PauseResumeButtonText = "⏸ PAUSE";
        PauseResumeButtonBackground = "#D97706";
        BatchProgressPercentage = 0;
        BatchProgressSummaryText = _operationTexts.StartBatchSummary;
        ClearDriveActivity();
        HasCurrentFileProgress = false;
        ThroughputText = _operationTexts.StartThroughput;
        EtaText = EtaSmoother.DEFAULT_ETA_TEXT;
        DurationFormatted = "0.0s";
        FilesCounterText = _operationTexts.StartFilesCounter;
        CurrentProgressPhase = _operationTexts.StartPhase;
        CurrentFileDetailText = _operationTexts.StartFileDetail;
        ApplyRunningUiState(_operationTexts.StartStatusText);
    }

    private string GetProgressStatus(OperationProgress progress) => _operationTexts.Kind == OperationKind.BackupCopy
        ? $"Copying ({progress.FilesDone}/{progress.FilesTotal}): {progress.CurrentFile}"
        : progress.Phase;

    private void ShowOperationProgress(OperationProgress progress)
    {
        CurrentProgressPhase = progress.Phase;

        if (progress.FilesTotal > 0)
        {
            IsBatchIndeterminate = false;
            double percentage = progress.BytesTotal > 0
                ? (progress.BytesDone / (double)progress.BytesTotal) * 100.0
                : (progress.FilesDone / (double)progress.FilesTotal) * 100.0;
            BatchProgressPercentage = Math.Min(100.0, percentage);
            BatchProgressSummaryText = progress.BytesTotal > 0
                ? $"{BatchProgressPercentage:F0}% ({FormatBytes(progress.BytesDone)} / {FormatBytes(progress.BytesTotal)})"
                : $"{BatchProgressPercentage:F0}% ({progress.FilesDone} / {progress.FilesTotal})";
            FilesCounterText = $"{progress.FilesDone} / {progress.FilesTotal}";
        }
        else
        {
            IsBatchIndeterminate = !progress.IsPaused;
            BatchProgressPercentage = 0;
            BatchProgressSummaryText = progress.BytesDone > 0
                ? $"Scanning: {progress.FilesDone} files ({FormatBytes(progress.BytesDone)})"
                : $"Scanning: {progress.FilesDone} files";
            FilesCounterText = $"{progress.FilesDone} found";
        }

        if (!string.IsNullOrEmpty(progress.CurrentFile))
        {
            CurrentFileDetailText = progress.FilesTotal == 0
                ? $"{_operationTexts.FolderPrefix}{progress.CurrentFile}"
                : progress.CurrentFile;
        }

        if (!string.IsNullOrWhiteSpace(progress.MultiDriveSpeedText))
        {
            ThroughputText = progress.MultiDriveSpeedText;
        }
        else if (progress.MegabytesPerSecond > 0)
        {
            ThroughputText = $"{progress.MegabytesPerSecond:F1} MB/s";
        }
        else if (progress.FilesPerSecond > 0)
        {
            ThroughputText = $"{progress.FilesPerSecond:N0} files/s";
        }
        else
        {
            ThroughputText = "-- MB/s";
        }

        EtaText = EtaSmoother.FormatTimeSpan(progress.TimeLeft);

        if (_operationTexts.Kind == OperationKind.BackupCopy)
        {
            ShowCurrentFileProgress(progress);
        }
    }

    private void ShowCurrentFileProgress(OperationProgress progress)
    {
        CurrentFileLabelText = Path.GetFileName(progress.CurrentFile);
        if (progress.CurrentFileBytesTotal > 0)
        {
            CurrentFileProgressPercentage = Math.Min(
                100.0,
                progress.CurrentFileBytesDone / (double)progress.CurrentFileBytesTotal * 100.0);
            CurrentFileProgressText =
                $"{FormatBytes(progress.CurrentFileBytesDone)} / {FormatBytes(progress.CurrentFileBytesTotal)}";
        }

        HasCurrentFileProgress = progress.CurrentFileBytesTotal > 0;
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
                CurrentProgressPhase = "Cancelled.";
                StateBadgeText = "CANCELLED";
                StateBadgeBackground = "#7F1D1D";
                StateBadgeForeground = "#F87171";
                break;
            case OperationState.Failed:
                Notice = new Notice(
                    NoticeSeverity.Error,
                    $"{_operationTexts.FailedMessagePrefix}{snapshot.Error?.Message}");
                StateBadgeText = "ERROR";
                StateBadgeBackground = "#7F1D1D";
                StateBadgeForeground = "#F87171";
                break;
        }

        if (_copyFailureText is not null)
        {
            Notice = new Notice(
                Notice is { Severity: NoticeSeverity.Error } ? NoticeSeverity.Error : NoticeSeverity.Warning,
                Notice is null ? _copyFailureText : $"{_copyFailureText} {Notice.Message}");
            _copyFailureText = null;
        }

        DurationFormatted = $"{snapshot.Elapsed.TotalSeconds:F1}s";
        EtaText = EtaSmoother.DEFAULT_ETA_TEXT;
        HasCurrentFileProgress = false;
        IsBatchIndeterminate = false;
        IsPausing = false;
        IsPaused = false;
        IsCancelling = false;
        CanPauseResume = false;
        PauseResumeButtonText = "⏸ PAUSE";
        PauseResumeButtonBackground = "#334155";

        // Last but one, because the window closes and other operations can start as soon as this changes. The
        // question goes after it: closed any earlier, it would look dismissed and the window would stay open.
        IsOperationActive = false;
        ShowCancelConfirmation = false;
    }

    // A duplicate scan says nothing about backup safety, so it takes back only its own results. A copy that stopped
    // keeps the list of missing files, so it can be repeated. A verification without current results must not leave
    // a verdict.
    private void DiscardOperationResults()
    {
        switch (_operationTexts.Kind)
        {
            case OperationKind.DuplicateScan:
                RetireDuplicateResults();
                break;
            case OperationKind.BackupCopy:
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

        await _session.RunAsync(ScanDuplicatesStepAsync);
    }

    private async Task ScanDuplicatesStepAsync(OperationRun run)
    {
        _operationTexts = _duplicateScanTexts;

        string trimmedSource = SourcePath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedSource))
        {
            ShowInputProblem("Please select a valid source directory to scan for duplicates.");
            return;
        }

        if (!Directory.Exists(trimmedSource))
        {
            InvalidateVerificationResults("Source directory not found");
            ShowInputProblem($"Source directory not found: {trimmedSource}");
            return;
        }

        if (Destinations.Count == 0)
        {
            ShowInputProblem("Please add at least one backup destination to scan for duplicates.");
            return;
        }

        List<BackupDestination> destinationModels = Destinations
            .Where(d => d.IsEnabled)
            .Select(d => d.ToModel())
            .ToList();

        if (destinationModels.Count == 0)
        {
            ShowInputProblem("Please enable at least one backup destination.");
            return;
        }

        VerificationMode mode = SelectedMode;
        FilterPreset preset = SelectedPreset;
        _operationInputsVersion = _verificationInputsVersion;

        _logger.Information(
            "Starting duplicate scan for source {SourcePath} across {DestCount} destinations",
            trimmedSource,
            destinationModels.Count);

        // Retire earlier results before the first await so a cancelled or failed scan cannot leave them behind.
        RetireDuplicateResults();
        DisplayedScanMode = FormatScanMode(mode);

        DuplicateScanResult scan = await run.StepAsync(OperationKind.DuplicateScan, step =>
            _duplicateScan.RunAsync(
                trimmedSource,
                destinationModels,
                mode,
                preset,
                step.Report<VerificationProgress>(OperationProgress.From),
                step.CancellationToken,
                step.PauseToken)).ConfigureAwait(true);

        // Nothing may be awaited from here on: the inputs could change between this check and the end of the run.
        if (HaveInputsChangedSinceStart)
        {
            _logger.Warning(
                "Discarding duplicate scan results for {SourcePath}: inputs changed during the scan",
                trimmedSource);
            Notice = new Notice(
                NoticeSeverity.Warning,
                "Inputs changed during the duplicate scan. Results were discarded; scan again.");
            return;
        }

        ApplyDuplicateScanResults(scan, destinationModels.Count);
    }

    private void ApplyDuplicateScanResults(DuplicateScanResult scan, int backupCount)
    {
        DuplicateAnalysisResult result = scan.Analysis;
        ApplyDuplicateResult(result, scan.HasSourceMedia, scan.CheckedBackupCount, backupCount);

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
        StateBadgeText = "FINISHED";
        StateBadgeBackground = "#064E3B";
        StateBadgeForeground = "#10B981";
        BatchProgressPercentage = 100;
        BatchProgressSummaryText = HasDuplicateScanResult
            ? $"{result.Groups.Count} duplicate groups found"
            : "Duplicates not checked";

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

        await _session.RunAsync(CopyThenVerifyAsync);
    }

    private async Task CopyThenVerifyAsync(OperationRun run)
    {
        _operationTexts = _backupCopyTexts;

        if (LastVerificationSummary is null || _lastResults.Count == 0 || Destinations.Count == 0)
        {
            return;
        }

        List<BackupDestinationViewModel> activeDestinations = Destinations.Where(d => d.IsEnabled).ToList();
        if (activeDestinations.Count == 0)
        {
            ShowInputProblem("No active backup destinations enabled to copy to.");
            return;
        }

        foreach (BackupDestinationViewModel dest in activeDestinations)
        {
            if (!TryValidateSourceAndDestinationPaths(SourcePath, dest.RootPath, out string validationError))
            {
                ShowInputProblem($"Cannot copy to '{dest.Name}': {validationError}");
                return;
            }
        }

        List<MediaFile> unprotectedFiles = _lastResults
            .Where(r => !r.IsFullyVerified)
            .Select(r => r.SourceFile)
            .ToList();

        if (unprotectedFiles.Count == 0)
        {
            Notice = new Notice(NoticeSeverity.Warning, "No unprotected files to copy.");
            return;
        }

        long requiredBytes = unprotectedFiles.Sum(f => f.FileLength);
        foreach (BackupDestinationViewModel dest in activeDestinations)
        {
            dest.RefreshCapacity();
            dest.CheckRequiredSpace(requiredBytes);
        }

        _logger.Information(
            "Starting copy of {UnprotectedCount} unprotected files across {DestCount} destinations",
            unprotectedFiles.Count,
            activeDestinations.Count);

        _operationTexts = _backupCopyTexts with { StartFilesCounter = $"0 / {unprotectedFiles.Count}" };
        List<string> targetPaths = activeDestinations.Select(d => d.RootPath).ToList();

        // The results are kept so a copy that stops can be repeated, but they no longer describe the backups.
        InputsChangedReason = "A backup copy started after the last verification";
        CopyBatchResult copied = await run.StepAsync(OperationKind.BackupCopy, step =>
            _mediaCopier.CopyMissingFilesAsync(
                unprotectedFiles,
                targetPaths,
                step.Report<CopyProgressInfo>(OperationProgress.From),
                step.CancellationToken,
                step.PauseToken)).ConfigureAwait(true);

        _copyFailureText = DescribeCopyFailures(copied, activeDestinations, unprotectedFiles.Count);

        // The backups are different now, so the old results must not survive if the verification cannot start.
        ClearVerificationResults("Backup copy finished");

        // Runs even after partial failures, so the results show what actually landed.
        await VerifyStepAsync(run).ConfigureAwait(true);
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
            shortfalls.Add(
                $"{failures.Count()} of {fileCount} files not copied to '{destination?.Name ?? failures.Key}'");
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

    private bool CanExportReport() => HasReportContent && !IsOperationActive;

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
                "Verification results changed before the report was saved. Verify again, then export.");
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

    private void ClearDriveActivity()
    {
        lock (_driveActivitiesLock)
        {
            DriveActivities.Clear();
            HasDriveActivity = false;
        }
    }

    private void ShowDriveReadings(IReadOnlyList<DriveReading> readings)
    {
        if (readings.Count == 0)
        {
            ClearDriveActivity();
            return;
        }

        lock (_driveActivitiesLock)
        {
            foreach (DriveReading reading in readings)
            {
                GetOrAddDriveActivity(reading.Id, reading.Name).Update(reading);
            }

            HasDriveActivity = true;
        }
    }

    private DriveActivityViewModel GetOrAddDriveActivity(string id, string name)
    {
        DriveActivityViewModel? existing = DriveActivities.FirstOrDefault(drive => drive.Id == id);
        if (existing is not null)
        {
            return existing;
        }

        DriveActivityViewModel added = new(id, name);
        DriveActivities.Add(added);
        return added;
    }

    public void Dispose()
    {
        _searchDebounceTimer?.Stop();
        _driveDetector.DriveChanged -= OnDriveChanged;
        _driveDetector.Dispose();
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        InspectorThumbnail?.Dispose();
    }
}
