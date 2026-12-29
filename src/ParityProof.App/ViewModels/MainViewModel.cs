using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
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
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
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

    private const string COLOR_SAFE = "#10B981"; // Emerald
    private const string COLOR_PARTIAL = "#F59E0B"; // Amber
    private const string COLOR_UNSAFE = "#F43F5E"; // Rose
    private const string COLOR_IDLE = "#3B82F6"; // Blue
    private const string SAFETY_BADGE_INPUTS_CHANGED = "INPUTS CHANGED - RE-VERIFY BEFORE FORMATTING";

    private static readonly OperationBadgeTexts _verificationBadges = new(
        RunningText: "VERIFICATION IN PROGRESS",
        RunningColor: "#0284C7",
        PausedText: "VERIFICATION PAUSED",
        PausedStatusMessage: "Operation paused.");

    private static readonly OperationBadgeTexts _duplicateAuditBadges = new(
        RunningText: "DUPLICATE AUDIT IN PROGRESS",
        RunningColor: "#D97706",
        PausedText: "DUPLICATE AUDIT PAUSED",
        PausedStatusMessage: "Operation paused.");

    private static readonly OperationBadgeTexts _backupCopyBadges = new(
        RunningText: "BACKUP COPY IN PROGRESS",
        RunningColor: "#0284C7",
        PausedText: "BACKUP COPY PAUSED",
        PausedStatusMessage: "Copy paused at file boundary.");

    private readonly IVerificationEngine _verificationEngine;
    private readonly IMediaCopier _mediaCopier;
    private readonly IDriveDetector _driveDetector;
    private readonly SqliteIndexCache _indexCache;
    private readonly IDuplicateAnalyzer _duplicateAnalyzer;
    private readonly Stopwatch _operationStopwatch = new();
    private readonly DispatcherTimer _elapsedTimer;
    private readonly object _pipelineStagesLock = new();
    private readonly object _destinationTelemetriesLock = new();

    private CancellationTokenSource? _cts;
    private PauseTokenSource? _pauseTokenSource;
    private VerificationSummary? _lastSummary;
    private IReadOnlyList<VerificationResultItem> _lastResults = Array.Empty<VerificationResultItem>();
    private int _verificationInputsVersion;
    private OperationBadgeTexts _activeOperationBadges = _verificationBadges;

    private sealed record OperationBadgeTexts(
        string RunningText,
        string RunningColor,
        string PausedText,
        string PausedStatusMessage);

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
        if (_lastSummary is not null && IsSamePath(value, _lastSummary.SourcePath))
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartOperation))]
    [NotifyPropertyChangedFor(nameof(CanStartCopy))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartOperation))]
    [NotifyPropertyChangedFor(nameof(CanStartCopy))]
    [NotifyPropertyChangedFor(nameof(CancelConfirmationMessage))]
    private bool _isCopying;

    public string CancelConfirmationMessage => IsCopying
        ? "Any partial file transfer will be safely removed."
        : "Verification progress will stop immediately.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartOperation))]
    [NotifyPropertyChangedFor(nameof(CanStartCopy))]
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
    private double _currentFileProgressPercentage;

    [ObservableProperty]
    private string _currentFileLabelText = "Current File";

    [ObservableProperty]
    private string _currentFileProgressText = string.Empty;

    [ObservableProperty]
    private string _throughputText = "0.0 MB/s";

    private readonly EtaSmoother _etaSmoother = new();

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

    [ObservableProperty]
    private string _statusMessage = "Ready. Select an SD card or directory to verify.";

    [ObservableProperty]
    private string _currentProgressPhase = "Ready. Select an SD card or directory to verify.";

    [ObservableProperty]
    private double _progressPercentage;

    [ObservableProperty]
    private string _safetyBadgeText = "READY FOR VERIFICATION";

    [ObservableProperty]
    private string _safetyBadgeColor = COLOR_IDLE;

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
    public void SetDuplicateFilterMode(string mode)
    {
        DuplicateFilterMode = mode;
    }

    [RelayCommand]
    private void ClearDuplicateFilters()
    {
        SearchText = string.Empty;
        DuplicateFilterMode = "All";
        ApplyFilter();
    }

    [ObservableProperty]
    private string _copyProgressText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPipelineStages))]
    private ObservableCollection<StageProgressViewModel> _pipelineStages = new();

    public bool HasPipelineStages => PipelineStages.Count > 0;

    [ObservableProperty]
    private SourceTelemetryViewModel _sourceTelemetry = new();

    public ObservableCollection<DestinationTelemetryViewModel> DestinationTelemetries { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEngineSubsections))]
    private bool _hasSourceTelemetry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEngineSubsections))]
    private bool _hasDestinationTelemetries;

    [ObservableProperty]
    private double _destinationCombinedSpeed;

    [ObservableProperty]
    private string _destinationCombinedSpeedFormatted = "-- MB/s";

    [ObservableProperty]
    private double _destinationCombinedPercentage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DestinationCombinedStatusBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(DestinationCombinedStatusBadgeForeground))]
    private string _destinationCombinedStatus = "PENDING";

    public string DestinationCombinedStatusBadgeBackground => DestinationCombinedStatus switch
    {
        "COMPLETE" or "VERIFIED" => "#064E3B",
        "VERIFYING" or "WRITING" => "#065F46",
        "PAUSED" => "#78350F",
        "SCANNING" => "#3B0764",
        _ => "#1F2937"
    };

    public string DestinationCombinedStatusBadgeForeground => DestinationCombinedStatus switch
    {
        "COMPLETE" or "VERIFIED" => "#34D399",
        "VERIFYING" or "WRITING" => "#10B981",
        "PAUSED" => "#FBBF24",
        "SCANNING" => "#C084FC",
        _ => "#9CA3AF"
    };

    [ObservableProperty]
    private string _destinationScanSummaryFormatted = "Scanning...";

    [ObservableProperty]
    private string _destinationVerifySummaryFormatted = "-- / --";

    public bool HasEngineSubsections => HasSourceTelemetry || HasDestinationTelemetries;

    [ObservableProperty]
    private double _copyProgressPercentage;

    [ObservableProperty]
    private string _copySpeedText = string.Empty;

    [ObservableProperty]
    private string _copyEtaText = string.Empty;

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
    private Bitmap? _inspectorThumbnail;

    [ObservableProperty]
    private bool _isLoadingThumbnail;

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
    {
        _selectedPreset = FilterPresets[0];

        _indexCache = new SqliteIndexCache();
        _duplicateAnalyzer = new DuplicateAnalyzer(_indexCache);
        _verificationEngine = new MultiDestinationVerifier(_indexCache, _duplicateAnalyzer);
        _mediaCopier = new MediaCopier();

        Destinations.CollectionChanged += OnDestinationsCollectionChanged;

        _driveDetector = DriveDetectorFactory.Create();
        _driveDetector.DriveChanged += OnDriveChanged;
        _driveDetector.Start();

        _elapsedTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _elapsedTimer.Tick += OnElapsedTimerTick;
    }

    internal MainViewModel(IVerificationEngine verificationEngine, IDuplicateAnalyzer duplicateAnalyzer)
        : this()
    {
        _verificationEngine = verificationEngine;
        _duplicateAnalyzer = duplicateAnalyzer;
    }

    internal VerificationSummary? LastVerificationSummary => _lastSummary;

    private void OnElapsedTimerTick(object? sender, EventArgs e)
    {
        if (!IsPaused && _operationStopwatch.IsRunning)
        {
            DurationFormatted = $"{_operationStopwatch.Elapsed.TotalSeconds:F1}s";
        }
    }

    private void OnDriveChanged(object? sender, DriveNotificationEventArgs e)
    {
        Dispatcher.UIThread.Post(() => ApplyDriveNotification(e));
    }

    internal void ApplyDriveNotification(DriveNotificationEventArgs e)
    {
        // A card swapped at the same mount path keeps SourcePath unchanged, so the drive event itself
        // must retire any verdict (finished or in flight) for media on that drive.
        bool affectsSource = IsSameOrUnderPath(_lastSummary?.SourcePath, e.DrivePath) ||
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
            StatusMessage = $"Removable media detected: {e.VolumeLabel} ({e.DrivePath})";
        }
        else if (e.EventType == DriveEventType.Removed)
        {
            if (affectsSource)
            {
                InvalidateVerificationResults("Source drive was removed");
            }

            StatusMessage = $"Drive removed: {e.DrivePath}";
            if (string.Equals(SourcePath, e.DrivePath, StringComparison.OrdinalIgnoreCase))
            {
                SourcePath = string.Empty;
            }
        }
    }

    private void InvalidateVerificationResults(string reason)
    {
        _verificationInputsVersion++;

        bool hadResults = _lastSummary is not null || AllItems.Count > 0 ||
            _duplicateOutcome != DuplicateState.NotScanned;

        _lastSummary = null;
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

        if (!hadResults)
        {
            return;
        }

        _logger.Information("Cleared previous verification results: {Reason}", reason);

        // A running operation owns the banner; it reports its own outcome when it finishes.
        if (IsOperationActive)
        {
            return;
        }

        DurationFormatted = "--:--";
        SafetyBadgeText = SAFETY_BADGE_INPUTS_CHANGED;
        SafetyBadgeColor = COLOR_IDLE;
        StatusMessage = $"{reason}. Previous results were cleared; verify again before formatting.";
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

    // The scanner returns an empty list for a missing folder, so an unplugged backup looks like a clean one.
    private static Task<int> CountConnectedBackupsAsync(IReadOnlyList<BackupDestination> destinations) =>
        Task.Run(() => destinations.Count(destination => Directory.Exists(destination.RootPath)));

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
            StatusMessage = validationError;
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
            StatusMessage = $"Invalid path: {ex.Message}";
            return;
        }

        bool isDuplicate = Destinations.Any(d =>
            TryCanonicalizePath(d.RootPath, out string existingDest) &&
            string.Equals(existingDest, canonicalDest, StringComparison.OrdinalIgnoreCase));

        if (isDuplicate)
        {
            StatusMessage = "Destination path has already been added.";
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
        if (_pauseTokenSource is null)
        {
            return;
        }

        if (!IsPaused && !IsPausing)
        {
            IsPausing = true;
            CanPauseResume = false;
            PauseResumeButtonText = "⏳ PAUSING...";
            StateBadgeText = "PAUSING...";
            StateBadgeBackground = "#78350F";
            StateBadgeForeground = "#FBBF24";
            StatusMessage = "Pausing operation...";
            _pauseTokenSource.Pause();
            _operationStopwatch.Stop();
        }
        else if (IsPaused)
        {
            IsPaused = false;
            IsPausing = false;
            CanPauseResume = true;
            PauseResumeButtonText = "⏸ PAUSE";
            PauseResumeButtonBackground = "#D97706";
            ApplyRunningUiState("Operation resumed.");
            _operationStopwatch.Start();
            _pauseTokenSource.Resume();
        }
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
        ShowCancelConfirmation = false;
        IsCancelling = true;
        CanPauseResume = false;
        StateBadgeText = "CANCELLING...";
        StateBadgeBackground = "#7F1D1D";
        StateBadgeForeground = "#F87171";
        SafetyBadgeText = "CANCELLING...";
        SafetyBadgeColor = "#7F1D1D";
        StatusMessage = "Cancelling operation and cleaning up...";

        _pauseTokenSource?.Resume();
        _cts?.Cancel();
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

    // Commands are disabled while an operation runs, but a caller that skips CanExecute must still not start a
    // second operation: it would replace the shared cancellation and pause sources and orphan the first one.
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

    [MemberNotNull(nameof(_cts), nameof(_pauseTokenSource))]
    private void StartOperationTokens()
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _pauseTokenSource = new PauseTokenSource();
    }

    // Progress reports are queued to the UI thread, so one posted before a pause, resume or cancel request can
    // arrive after it. Only the state the user last asked for is applied.
    private void ApplyPausedUiState()
    {
        if (IsCancelling || _pauseTokenSource is not { IsPaused: true })
        {
            return;
        }

        IsPausing = false;
        IsPaused = true;
        CanPauseResume = true;
        PauseResumeButtonText = "▶ RESUME";
        PauseResumeButtonBackground = "#059669";
        StateBadgeText = "PAUSED";
        StateBadgeBackground = "#78350F";
        StateBadgeForeground = "#FBBF24";
        SafetyBadgeText = _activeOperationBadges.PausedText;
        SafetyBadgeColor = "#D97706";
        StatusMessage = _activeOperationBadges.PausedStatusMessage;
    }

    private void ApplyRunningUiState(string statusMessage)
    {
        if (IsPausing || IsPaused || IsCancelling)
        {
            return;
        }

        StateBadgeText = "RUNNING";
        StateBadgeBackground = "#064E3B";
        StateBadgeForeground = "#10B981";
        SafetyBadgeText = _activeOperationBadges.RunningText;
        SafetyBadgeColor = _activeOperationBadges.RunningColor;
        StatusMessage = statusMessage;
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task VerifyAsync()
    {
        if (IsAnotherOperationActive("verification"))
        {
            return;
        }

        string trimmedSource = SourcePath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedSource))
        {
            StatusMessage = "Please select a valid source directory.";
            return;
        }

        if (!Directory.Exists(trimmedSource))
        {
            InvalidateVerificationResults("Source directory not found");
            StatusMessage = $"Source directory not found: {trimmedSource}";
            return;
        }

        if (Destinations.Count == 0)
        {
            StatusMessage = "Please add at least one backup destination.";
            return;
        }

        foreach (BackupDestinationViewModel dest in Destinations.Where(d => d.IsEnabled))
        {
            if (!TryValidateSourceAndDestinationPaths(trimmedSource, dest.RootPath, out string validationError))
            {
                StatusMessage = $"Destination '{dest.Name}' conflict: {validationError}";
                return;
            }
        }

        SourcePath = trimmedSource;

        IsRunning = true;
        IsOperationActive = true;

        // Retire the previous verdict before the first await so a cancelled or failed run cannot leave it behind.
        InvalidateVerificationResults("New verification started");
        int inputsVersion = _verificationInputsVersion;

        IsBatchIndeterminate = true;
        IsPausing = false;
        IsPaused = false;
        IsCancelling = false;
        ShowCancelConfirmation = false;
        CanPauseResume = true;
        OperationTitle = "MEDIA VERIFICATION";
        OperationAccentColor = "#38BDF8";
        DisplayedScanMode = FormatScanMode(SelectedMode);
        StateBadgeText = "RUNNING";
        StateBadgeBackground = "#064E3B";
        StateBadgeForeground = "#10B981";
        _activeOperationBadges = _verificationBadges;
        SafetyBadgeText = _activeOperationBadges.RunningText;
        SafetyBadgeColor = _activeOperationBadges.RunningColor;
        StatusMessage = "Scanning source and destination directories...";
        PauseResumeButtonText = "⏸ PAUSE";
        PauseResumeButtonBackground = "#D97706";
        BatchProgressPercentage = 0;
        BatchProgressSummaryText = "Scanning directory...";
        lock (_pipelineStagesLock)
        {
            PipelineStages.Clear();
        }
        OnPropertyChanged(nameof(HasPipelineStages));
        HasSourceTelemetry = false;
        HasDestinationTelemetries = false;
        lock (_destinationTelemetriesLock)
        {
            DestinationTelemetries.Clear();
        }
        DestinationCombinedSpeed = 0;
        DestinationCombinedSpeedFormatted = "-- MB/s";
        DestinationCombinedPercentage = 0;
        DestinationCombinedStatus = "PENDING";
        DestinationScanSummaryFormatted = "Pending...";
        DestinationVerifySummaryFormatted = "-- / --";
        CurrentFileProgressPercentage = 0;
        ThroughputText = "0.0 MB/s";
        _etaSmoother.Reset();
        EtaText = _etaSmoother.CurrentEtaText;
        FilesCounterText = "0 found";
        CurrentProgressPhase = "Scanning Source Directory...";
        CurrentFileDetailText = "Traversing file tree...";

        StartOperationTokens();
        _operationStopwatch.Restart();
        _elapsedTimer.Start();

        List<BackupDestination> destinationModels = Destinations
            .Where(d => d.IsEnabled)
            .Select(d => d.ToModel())
            .ToList();

        _logger.Information(
            "Starting verification for source {SourcePath} with {DestCount} destinations in {Mode} mode",
            trimmedSource,
            destinationModels.Count,
            SelectedMode);

        try
        {
            Progress<VerificationProgress> progress = new(p =>
            {
                CurrentProgressPhase = p.Phase;
                if (p.IsPaused)
                {
                    ApplyPausedUiState();
                }
                else
                {
                    ApplyRunningUiState(p.Phase);
                }

                if (p.TotalFiles > 0)
                {
                    IsBatchIndeterminate = false;
                    double bytePercentage = p.TotalBytes > 0
                        ? (p.ProcessedBytes / (double)p.TotalBytes) * 100.0
                        : (p.ProcessedFiles / (double)p.TotalFiles) * 100.0;
                    BatchProgressPercentage = Math.Min(100.0, bytePercentage);
                    ProgressPercentage = BatchProgressPercentage;
                    BatchProgressSummaryText = p.TotalBytes > 0
                        ? $"{BatchProgressPercentage:F0}% ({FormatBytes(p.ProcessedBytes)} / {FormatBytes(p.TotalBytes)})"
                        : $"{BatchProgressPercentage:F0}% ({p.ProcessedFiles} / {p.TotalFiles})";
                    FilesCounterText = $"{p.ProcessedFiles} / {p.TotalFiles}";
                }
                else
                {
                    IsBatchIndeterminate = !p.IsPaused;
                    BatchProgressPercentage = 0;
                    BatchProgressSummaryText = p.ProcessedBytes > 0
                        ? $"Scanning: {p.ProcessedFiles} files ({FormatBytes(p.ProcessedBytes)})"
                        : $"Scanning: {p.ProcessedFiles} files";
                    FilesCounterText = $"{p.ProcessedFiles} found";
                }

                if (p.Stages is not null && p.Stages.Count > 0)
                {
                    UpdatePipelineStages(p.Stages);
                }

                if (p.SourceTelemetry is not null)
                {
                    SourceTelemetry.UpdateFrom(p.SourceTelemetry);
                    HasSourceTelemetry = true;
                }

                if (p.DestinationTelemetries is not null && p.DestinationTelemetries.Count > 0)
                {
                    SyncDestinationTelemetries(p.DestinationTelemetries);
                }

                if (!string.IsNullOrEmpty(p.CurrentFile))
                {
                    CurrentFileDetailText = p.TotalFiles == 0 ? $"Traversing: {p.CurrentFile}" : p.CurrentFile;
                    CurrentFileLabelText = Path.GetFileName(p.CurrentFile);
                    if (string.IsNullOrEmpty(CurrentFileLabelText))
                    {
                        CurrentFileLabelText = p.CurrentFile;
                    }
                }

                if (p.CurrentFileBytes > 0)
                {
                    CurrentFileProgressPercentage = Math.Min(100.0, (p.CurrentFileProcessedBytes / (double)p.CurrentFileBytes) * 100.0);
                    CurrentFileProgressText = $"{FormatBytes(p.CurrentFileProcessedBytes)} / {FormatBytes(p.CurrentFileBytes)}";
                }
                else
                {
                    CurrentFileProgressPercentage = 0;
                    CurrentFileProgressText = string.Empty;
                }

                if (!string.IsNullOrWhiteSpace(p.MultiDriveThroughputText))
                {
                    ThroughputText = p.MultiDriveThroughputText;
                }
                else if (p.MegaBytesPerSecond > 0)
                {
                    ThroughputText = $"{p.MegaBytesPerSecond:F1} MB/s";
                }
                else if (p.ScanRateFilesPerSecond > 0)
                {
                    ThroughputText = $"{p.ScanRateFilesPerSecond:N0} files/s";
                }
                else
                {
                    ThroughputText = "-- MB/s";
                }

                EtaText = _etaSmoother.RegisterSample(p.EstimatedTimeRemaining);
            });

            bool scanDuplicates = ScanDuplicatesDuringVerification;

            // Offload to background thread pool to ensure UI Dispatcher never blocks during I/O
            (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
                await Task.Run(() => _verificationEngine.VerifyAsync(
                    trimmedSource,
                    destinationModels,
                    SelectedMode,
                    SelectedPreset,
                    progress,
                    _cts.Token,
                    _pauseTokenSource.Token,
                    scanDuplicates: scanDuplicates)).ConfigureAwait(true);

            int connectedBackupCount = scanDuplicates
                ? await CountConnectedBackupsAsync(destinationModels).ConfigureAwait(true)
                : 0;

            if (inputsVersion != _verificationInputsVersion)
            {
                _logger.Warning(
                    "Discarding verification results for {SourcePath}: inputs changed during the run",
                    trimmedSource);
                SafetyBadgeText = SAFETY_BADGE_INPUTS_CHANGED;
                SafetyBadgeColor = COLOR_IDLE;
                StatusMessage = "Inputs changed during verification. Results were discarded; " +
                    "verify again before formatting.";
                CurrentProgressPhase = StatusMessage;
                return;
            }

            _lastSummary = summary;
            _lastResults = results;
            ExportReportCommand.NotifyCanExecuteChanged();

            TotalFiles = summary.TotalFiles;
            TotalSizeFormatted = $"{(summary.TotalBytes / (1024.0 * 1024.0 * 1024.0)):F2} GB";
            VerifiedCount = summary.FullyVerifiedFiles;
            PartialCount = summary.PartiallyVerifiedFiles;
            MissingCount = summary.MissingFiles;
            CorruptCount = summary.CorruptFiles;
            DurationFormatted = $"{summary.Duration.TotalSeconds:F1}s";
            DisplayedScanMode = FormatScanMode(summary.Mode);

            ApplySafetyVerdict(summary);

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

            if (scanDuplicates)
            {
                ApplyDuplicateResult(
                    summary.DuplicateAnalysis ?? DuplicateAnalysisResult.Empty,
                    hasSourceMedia: summary.TotalFiles > 0,
                    connectedBackupCount,
                    destinationModels.Count);

                if (!HasDuplicateScanResult)
                {
                    _lastSummary = summary with { DuplicateAnalysis = null };
                }
            }

            HasResults = true;
            UnprotectedFileCount = summary.MissingFiles + summary.PartiallyVerifiedFiles + summary.CorruptFiles;
            StatusMessage = $"Verification complete: {FormatStatusCounts(summary)} in {DurationFormatted}.";

            OperationTitle = "VERIFICATION COMPLETE";
            OperationAccentColor = summary.SafetyStatus switch
            {
                OverallSafetyStatus.SafeToFormat => COLOR_SAFE,
                OverallSafetyStatus.PartiallyBackedUp => COLOR_PARTIAL,
                OverallSafetyStatus.NoMediaFound => "#64748B",
                _ => COLOR_UNSAFE
            };
            StateBadgeText = "FINISHED";
            StateBadgeBackground = "#064E3B";
            StateBadgeForeground = "#10B981";
            CurrentProgressPhase = StatusMessage;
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
        catch (OperationCanceledException)
        {
            _logger.Information("Verification cancelled by user for source {SourcePath}", SourcePath);
            SafetyBadgeText = "VERIFICATION CANCELLED";
            SafetyBadgeColor = "#7F1D1D";
            StatusMessage = "Verification cancelled by user.";
            CurrentProgressPhase = "Cancelled.";
            StateBadgeText = "CANCELLED";
            StateBadgeBackground = "#7F1D1D";
            StateBadgeForeground = "#F87171";
        }
        catch (Exception ex)
        {
            _logger.Error(
                ex,
                "Verification failed for source {SourcePath} across {DestCount} destinations",
                SourcePath,
                Destinations.Count);
            SafetyBadgeText = "VERIFICATION FAILED";
            SafetyBadgeColor = "#7F1D1D";
            StatusMessage = $"Error: {ex.Message}";
            StateBadgeText = "ERROR";
            StateBadgeBackground = "#7F1D1D";
            StateBadgeForeground = "#F87171";
        }
        finally
        {
            _elapsedTimer.Stop();
            _operationStopwatch.Stop();
            DurationFormatted = $"{_operationStopwatch.Elapsed.TotalSeconds:F1}s";
            _etaSmoother.Reset();
            EtaText = _etaSmoother.CurrentEtaText;
            IsRunning = false;
            IsOperationActive = false;
            IsBatchIndeterminate = false;
            IsPausing = false;
            IsPaused = false;
            IsCancelling = false;
            ShowCancelConfirmation = false;
            CanPauseResume = false;
            PauseResumeButtonText = "⏸ PAUSE";
            PauseResumeButtonBackground = "#334155";
        }
    }

    private static string FormatStatusCounts(VerificationSummary summary)
    {
        List<string> counts = new() { $"{summary.FullyVerifiedFiles} verified" };
        if (summary.PartiallyVerifiedFiles > 0)
        {
            counts.Add($"{summary.PartiallyVerifiedFiles} partially backed up");
        }

        if (summary.MissingFiles > 0)
        {
            counts.Add($"{summary.MissingFiles} missing");
        }

        if (summary.CorruptFiles > 0)
        {
            counts.Add($"{summary.CorruptFiles} corrupt");
        }

        return string.Join(", ", counts);
    }

    private void ApplySafetyVerdict(VerificationSummary summary)
    {
        int verifiedWithAtLeastOneCopy = summary.FullyVerifiedFiles + summary.PartiallyVerifiedFiles;
        double backupPercentage = summary.TotalFiles > 0
            ? (double)verifiedWithAtLeastOneCopy / summary.TotalFiles * 100.0
            : 0.0;
        int unprotectedCount = summary.MissingFiles + summary.CorruptFiles;

        SafetyBadgeText = summary.SafetyStatus switch
        {
            OverallSafetyStatus.SafeToFormat => "SAFE TO FORMAT - 100% BACKED UP",
            OverallSafetyStatus.PartiallyBackedUp => $"PARTIALLY BACKED UP - 100% SINGLE COPY ({(summary.PartiallyVerifiedFiles == 1 ? "1 NEEDS" : $"{summary.PartiallyVerifiedFiles} NEED")} REDUNDANCY)",
            OverallSafetyStatus.NoMediaFound => "NO MEDIA DETECTED - DO NOT FORMAT",
            _ => $"UNSAFE TO FORMAT - {backupPercentage:F0}% BACKED UP ({unprotectedCount} UNPROTECTED)"
        };

        SafetyBadgeColor = summary.SafetyStatus switch
        {
            OverallSafetyStatus.SafeToFormat => COLOR_SAFE,
            OverallSafetyStatus.PartiallyBackedUp => COLOR_PARTIAL,
            OverallSafetyStatus.NoMediaFound => "#64748B",
            _ => COLOR_UNSAFE
        };
    }

    // A duplicate audit says nothing about backup safety, so its outcome never replaces a current verdict.
    private void ShowSafetyBannerAfterDuplicateAudit(string auditOutcomeText, string auditOutcomeColor)
    {
        if (_lastSummary is not null)
        {
            ApplySafetyVerdict(_lastSummary);
            return;
        }

        SafetyBadgeText = auditOutcomeText;
        SafetyBadgeColor = auditOutcomeColor;
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task ScanDuplicatesAsync()
    {
        if (IsAnotherOperationActive("duplicate audit"))
        {
            return;
        }

        string trimmedSource = SourcePath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedSource))
        {
            StatusMessage = "Please select a valid source directory to scan for duplicates.";
            return;
        }

        if (!Directory.Exists(trimmedSource))
        {
            InvalidateVerificationResults("Source directory not found");
            StatusMessage = $"Source directory not found: {trimmedSource}";
            return;
        }

        if (Destinations.Count == 0)
        {
            StatusMessage = "Please add at least one backup destination to scan for duplicates.";
            return;
        }

        List<BackupDestination> destinationModels = Destinations
            .Where(d => d.IsEnabled)
            .Select(d => d.ToModel())
            .ToList();

        if (destinationModels.Count == 0)
        {
            StatusMessage = "Please enable at least one backup destination.";
            return;
        }

        IsRunning = true;
        IsOperationActive = true;

        // Retire earlier results before the first await so a cancelled or failed scan cannot leave them behind.
        ClearDuplicateResults();
        if (_lastSummary is not null)
        {
            _lastSummary = _lastSummary with { DuplicateAnalysis = null };
        }
        int inputsVersion = _verificationInputsVersion;

        IsBatchIndeterminate = true;
        IsPausing = false;
        IsPaused = false;
        IsCancelling = false;
        ShowCancelConfirmation = false;
        CanPauseResume = true;
        OperationTitle = "DUPLICATE STORAGE AUDIT";
        OperationAccentColor = "#F59E0B";
        DisplayedScanMode = FormatScanMode(SelectedMode);
        StateBadgeText = "RUNNING";
        StateBadgeBackground = "#064E3B";
        StateBadgeForeground = "#10B981";
        _activeOperationBadges = _duplicateAuditBadges;
        SafetyBadgeText = _activeOperationBadges.RunningText;
        SafetyBadgeColor = _activeOperationBadges.RunningColor;
        StatusMessage = "Scanning destination directories for duplicate media...";
        PauseResumeButtonText = "⏸ PAUSE";
        PauseResumeButtonBackground = "#D97706";
        BatchProgressPercentage = 0;
        BatchProgressSummaryText = "Scanning destinations...";
        CurrentFileProgressPercentage = 0;
        ThroughputText = "-- MB/s";
        _etaSmoother.Reset();
        EtaText = _etaSmoother.CurrentEtaText;
        FilesCounterText = "0 files";
        CurrentProgressPhase = "Scanning Destination Directories...";
        CurrentFileDetailText = "Traversing destination file trees...";

        StartOperationTokens();
        _operationStopwatch.Restart();
        _elapsedTimer.Start();

        _logger.Information(
            "Starting duplicate scan for source {SourcePath} across {DestCount} destinations",
            trimmedSource,
            destinationModels.Count);

        try
        {
            Progress<VerificationProgress> progress = new(p =>
            {
                CurrentProgressPhase = p.Phase;
                if (p.IsPaused)
                {
                    ApplyPausedUiState();
                }
                else
                {
                    ApplyRunningUiState(p.Phase);
                }

                if (!string.IsNullOrEmpty(p.CurrentFile))
                {
                    CurrentFileDetailText = p.CurrentFile;
                    CurrentFileLabelText = Path.GetFileName(p.CurrentFile);
                }

                if (p.TotalFiles > 0)
                {
                    IsBatchIndeterminate = false;
                    BatchProgressPercentage = (p.ProcessedFiles / (double)p.TotalFiles) * 100.0;
                    BatchProgressSummaryText = $"{BatchProgressPercentage:F0}% ({p.ProcessedFiles} / {p.TotalFiles})";
                    FilesCounterText = $"{p.ProcessedFiles} / {p.TotalFiles}";
                }
                else
                {
                    IsBatchIndeterminate = !p.IsPaused;
                    BatchProgressPercentage = 0;
                    BatchProgressSummaryText = p.ProcessedBytes > 0
                        ? $"Scanning: {p.ProcessedFiles} files ({FormatBytes(p.ProcessedBytes)})"
                        : $"Scanning: {p.ProcessedFiles} files";
                    FilesCounterText = $"{p.ProcessedFiles} found";
                }

                if (p.CurrentFileBytes > 0)
                {
                    CurrentFileProgressPercentage = Math.Min(100.0, (p.CurrentFileProcessedBytes / (double)p.CurrentFileBytes) * 100.0);
                    CurrentFileProgressText = $"{FormatBytes(p.CurrentFileProcessedBytes)} / {FormatBytes(p.CurrentFileBytes)}";
                }
                else
                {
                    CurrentFileProgressPercentage = 0;
                    CurrentFileProgressText = string.Empty;
                }

                if (p.MegaBytesPerSecond > 0)
                {
                    ThroughputText = $"{p.MegaBytesPerSecond:F1} MB/s";
                }
                else if (p.ScanRateFilesPerSecond > 0)
                {
                    ThroughputText = $"{p.ScanRateFilesPerSecond:N0} files/s";
                }
                else
                {
                    ThroughputText = "-- MB/s";
                }

                if (p.Stages is not null && p.Stages.Count > 0)
                {
                    UpdatePipelineStages(p.Stages);
                }

                if (p.SourceTelemetry is not null)
                {
                    SourceTelemetry.UpdateFrom(p.SourceTelemetry);
                    HasSourceTelemetry = true;
                }

                if (p.DestinationTelemetries is not null && p.DestinationTelemetries.Count > 0)
                {
                    SyncDestinationTelemetries(p.DestinationTelemetries);
                }

                EtaText = _etaSmoother.RegisterSample(p.EstimatedTimeRemaining);
            });

            DuplicateAnalysisResult? analysis = await Task.Run(async () =>
            {
                _cts.Token.ThrowIfCancellationRequested();
                IReadOnlyList<MediaFile> sourceFiles = await FastDirectoryScanner.ScanDirectoryAsync(
                    trimmedSource,
                    SelectedPreset,
                    phaseName: "Scanning Source Directory...",
                    referenceTotalFiles: 0,
                    referenceTotalBytes: 0,
                    progress: progress,
                    cancellationToken: _cts.Token,
                    pauseToken: _pauseTokenSource.Token).ConfigureAwait(false);

                if (sourceFiles.Count == 0)
                {
                    return null;
                }

                Task<(string Id, IReadOnlyList<MediaFile> Files)>[] destScanTasks = destinationModels
                    .Select(async dest =>
                    {
                        IReadOnlyList<MediaFile> files = await FastDirectoryScanner.ScanDirectoryAsync(
                            dest.RootPath,
                            SelectedPreset,
                            phaseName: $"Indexing: {dest.Name}",
                            referenceTotalFiles: 0,
                            referenceTotalBytes: 0,
                            progress: progress,
                            cancellationToken: _cts.Token,
                            pauseToken: _pauseTokenSource.Token).ConfigureAwait(false);
                        return (dest.Id, files);
                    })
                    .ToArray();

                (string Id, IReadOnlyList<MediaFile> Files)[] scannedResults =
                    await Task.WhenAll(destScanTasks).ConfigureAwait(false);

                Dictionary<string, IReadOnlyList<MediaFile>> destinationFiles = new();
                foreach ((string destId, IReadOnlyList<MediaFile> files) in scannedResults)
                {
                    destinationFiles[destId] = files;
                }

                return await _duplicateAnalyzer.AnalyzeDuplicatesAsync(
                    sourceFiles,
                    destinationModels,
                    destinationFiles,
                    SelectedMode,
                    progress,
                    _cts.Token,
                    _pauseTokenSource.Token).ConfigureAwait(false);
            }).ConfigureAwait(true);

            int connectedBackupCount = await CountConnectedBackupsAsync(destinationModels).ConfigureAwait(true);

            if (inputsVersion != _verificationInputsVersion)
            {
                _logger.Warning(
                    "Discarding duplicate scan results for {SourcePath}: inputs changed during the scan",
                    trimmedSource);
                ShowSafetyBannerAfterDuplicateAudit(SAFETY_BADGE_INPUTS_CHANGED, COLOR_IDLE);
                StatusMessage = "Inputs changed during the duplicate scan. Results were discarded; scan again.";
                CurrentProgressPhase = StatusMessage;
                return;
            }

            DuplicateAnalysisResult result = analysis ?? DuplicateAnalysisResult.Empty;
            ApplyDuplicateResult(result, analysis is not null, connectedBackupCount, destinationModels.Count);
            DisplayedScanMode = FormatScanMode(SelectedMode);

            ActiveTab = "Duplicates";
            ApplyFilter();

            if (_lastSummary is not null && HasDuplicateScanResult)
            {
                _lastSummary = _lastSummary with { DuplicateAnalysis = result };
            }

            ShowSafetyBannerAfterDuplicateAudit(
                HasDuplicateScanResult ? "DUPLICATE AUDIT COMPLETE" : "DUPLICATES NOT CHECKED",
                COLOR_IDLE);

            string uncheckedBackupsText = _duplicateUncheckedBackupCount > 0 ? $" {FormatUncheckedBackups()}" : string.Empty;
            StatusMessage = _duplicateOutcome switch
            {
                DuplicateState.HasGroups =>
                    $"Duplicate scan complete: {result.TotalDuplicateCopies} " +
                    $"{(result.TotalDuplicateCopies == 1 ? "duplicate" : "duplicates")} found. " +
                    $"{ReclaimableSpaceFormatted} reclaimable.{uncheckedBackupsText}",
                DuplicateState.NoneFound => $"Duplicate scan complete: {DuplicateMessage}{uncheckedBackupsText}",
                DuplicateState.NotScanned => FormatUncheckedBackups(),
                _ => DuplicateMessage
            };
            StateBadgeText = "FINISHED";
            StateBadgeBackground = "#064E3B";
            StateBadgeForeground = "#10B981";
            CurrentProgressPhase = StatusMessage;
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
        catch (OperationCanceledException)
        {
            _logger.Information("Duplicate scan cancelled by user for source {SourcePath}", SourcePath);
            ShowSafetyBannerAfterDuplicateAudit("DUPLICATE AUDIT CANCELLED", "#7F1D1D");
            StatusMessage = "Duplicate scan cancelled by user.";
            CurrentProgressPhase = "Cancelled.";
            StateBadgeText = "CANCELLED";
            StateBadgeBackground = "#7F1D1D";
            StateBadgeForeground = "#F87171";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Duplicate scan failed for source {SourcePath}", SourcePath);
            ShowSafetyBannerAfterDuplicateAudit("DUPLICATE AUDIT FAILED", "#7F1D1D");
            StatusMessage = $"Duplicate scan error: {ex.Message}";
            StateBadgeText = "ERROR";
            StateBadgeBackground = "#7F1D1D";
            StateBadgeForeground = "#F87171";
        }
        finally
        {
            _elapsedTimer.Stop();
            _operationStopwatch.Stop();
            DurationFormatted = $"{_operationStopwatch.Elapsed.TotalSeconds:F1}s";
            _etaSmoother.Reset();
            EtaText = _etaSmoother.CurrentEtaText;
            IsRunning = false;
            IsOperationActive = false;
            IsBatchIndeterminate = false;
            IsPausing = false;
            IsPaused = false;
            IsCancelling = false;
            ShowCancelConfirmation = false;
            CanPauseResume = false;
            PauseResumeButtonText = "⏸ PAUSE";
            PauseResumeButtonBackground = "#334155";
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartCopy))]
    private async Task CopyMissingAsync()
    {
        if (IsAnotherOperationActive("backup copy"))
        {
            return;
        }

        if (_lastSummary is null || _lastResults.Count == 0 || Destinations.Count == 0)
        {
            return;
        }

        List<BackupDestinationViewModel> activeDestinations = Destinations.Where(d => d.IsEnabled).ToList();
        if (activeDestinations.Count == 0)
        {
            StatusMessage = "No active backup destinations enabled to copy to.";
            return;
        }

        foreach (BackupDestinationViewModel dest in activeDestinations)
        {
            if (!TryValidateSourceAndDestinationPaths(SourcePath, dest.RootPath, out string validationError))
            {
                StatusMessage = $"Cannot copy to '{dest.Name}': {validationError}";
                return;
            }
        }

        List<MediaFile> unprotectedFiles = _lastResults
            .Where(r => !r.IsFullyVerified)
            .Select(r => r.SourceFile)
            .ToList();

        if (unprotectedFiles.Count == 0)
        {
            StatusMessage = "No unprotected files to copy.";
            return;
        }

        long requiredBytes = unprotectedFiles.Sum(f => f.FileLength);
        foreach (BackupDestinationViewModel dest in activeDestinations)
        {
            dest.RefreshCapacity();
            dest.CheckRequiredSpace(requiredBytes);
        }

        BackupDestinationViewModel? overflowDest = activeDestinations.FirstOrDefault(d => d.HasCapacityWarning);
        if (overflowDest is not null)
        {
            StatusMessage = $"Warning: '{overflowDest.Name}' has low space ({overflowDest.CapacityWarningText}).";
        }

        IsCopying = true;
        IsOperationActive = true;
        IsBatchIndeterminate = false;
        IsPausing = false;
        IsPaused = false;
        IsCancelling = false;
        ShowCancelConfirmation = false;
        CanPauseResume = true;
        OperationTitle = "BACKUP COPY TRANSFER";
        OperationAccentColor = "#F59E0B";
        StateBadgeText = "RUNNING";
        StateBadgeBackground = "#064E3B";
        StateBadgeForeground = "#10B981";
        _activeOperationBadges = _backupCopyBadges;
        SafetyBadgeText = _activeOperationBadges.RunningText;
        SafetyBadgeColor = _activeOperationBadges.RunningColor;
        StatusMessage = "Transferring unprotected media files...";
        PauseResumeButtonText = "⏸ PAUSE";
        PauseResumeButtonBackground = "#D97706";
        BatchProgressPercentage = 0;
        BatchProgressSummaryText = "0% (0 / 0)";
        lock (_pipelineStagesLock)
        {
            PipelineStages.Clear();
        }
        OnPropertyChanged(nameof(HasPipelineStages));
        HasSourceTelemetry = false;
        HasDestinationTelemetries = false;
        lock (_destinationTelemetriesLock)
        {
            DestinationTelemetries.Clear();
        }
        DestinationCombinedSpeed = 0;
        DestinationCombinedSpeedFormatted = "-- MB/s";
        DestinationCombinedPercentage = 0;
        DestinationCombinedStatus = "PENDING";
        DestinationScanSummaryFormatted = "Pending...";
        DestinationVerifySummaryFormatted = "-- / --";
        CurrentFileProgressPercentage = 0;
        ThroughputText = "0.0 MB/s";
        _etaSmoother.Reset();
        EtaText = _etaSmoother.CurrentEtaText;
        FilesCounterText = $"0 / {unprotectedFiles.Count}";
        CurrentProgressPhase = "Starting copy transfer...";
        CurrentFileDetailText = "Preparing file streams...";

        StartOperationTokens();
        _operationStopwatch.Restart();
        _elapsedTimer.Start();

        _logger.Information(
            "Starting copy of {UnprotectedCount} unprotected files across {DestCount} destinations",
            unprotectedFiles.Count,
            activeDestinations.Count);

        List<string> targetPaths = activeDestinations.Select(d => d.RootPath).ToList();
        bool copySucceeded = false;
        string? copyFailureText = null;
        try
        {
            Progress<CopyProgressInfo> copyProgress = new(p =>
            {
                if (p.IsPaused)
                {
                    ApplyPausedUiState();
                }
                else
                {
                    ApplyRunningUiState($"Copying ({p.FilesCompleted}/{p.TotalFiles}): {p.CurrentFileName}");
                }

                CurrentProgressPhase = $"Copying: {p.CurrentFileName}";
                CurrentFileDetailText = p.CurrentFileName;
                CurrentFileLabelText = Path.GetFileName(p.CurrentFileName);
                CopyProgressText = $"Copying ({p.FilesCompleted}/{p.TotalFiles}): {p.CurrentFileName}";

                if (p.TotalBytes > 0)
                {
                    BatchProgressPercentage = (p.CopiedBytes / (double)p.TotalBytes) * 100.0;
                    CopyProgressPercentage = BatchProgressPercentage;
                    BatchProgressSummaryText = $"{BatchProgressPercentage:F0}% ({FormatBytes(p.CopiedBytes)} / {FormatBytes(p.TotalBytes)})";
                }

                if (p.CurrentFileBytes > 0)
                {
                    CurrentFileProgressPercentage = Math.Min(100.0, (p.CurrentFileCopiedBytes / (double)p.CurrentFileBytes) * 100.0);
                    CurrentFileProgressText = $"{FormatBytes(p.CurrentFileCopiedBytes)} / {FormatBytes(p.CurrentFileBytes)}";
                }
                else
                {
                    CurrentFileProgressPercentage = 0;
                    CurrentFileProgressText = string.Empty;
                }

                FilesCounterText = $"{p.FilesCompleted} / {p.TotalFiles}";
                CopySpeedText = $"{p.MegaBytesPerSecond:F1} MB/s";
                ThroughputText = CopySpeedText;

                string eta = _etaSmoother.RegisterSample(p.EstimatedTimeRemaining);
                CopyEtaText = $"ETA: {eta}";
                EtaText = eta;

                if (p.Stages is not null && p.Stages.Count > 0)
                {
                    UpdatePipelineStages(p.Stages);
                }

                if (p.SourceTelemetry is not null)
                {
                    SourceTelemetry.UpdateFrom(p.SourceTelemetry);
                    HasSourceTelemetry = true;
                }

                if (p.DestinationTelemetries is not null && p.DestinationTelemetries.Count > 0)
                {
                    SyncDestinationTelemetries(p.DestinationTelemetries);
                }
            });

            CopyBatchResult copyResult = await Task.Run(() => _mediaCopier.CopyMissingFilesAsync(
                unprotectedFiles,
                targetPaths,
                copyProgress,
                _cts.Token,
                _pauseTokenSource.Token)).ConfigureAwait(true);

            // Re-verification runs even after partial failures so the results show what actually landed.
            copySucceeded = true;
            int completedCount = copyResult.CopiedCount + copyResult.SkippedCount;
            if (copyResult.FailedFileCount == 0)
            {
                StatusMessage = $"Copied and verified {completedCount} files. Re-running verification...";

                _logger.Information(
                    "Successfully copied and verified {CopiedCount} unprotected files",
                    completedCount);
            }
            else
            {
                // Failures are per destination, so name each one that missed files: a failing secondary stick
                // must not read as if the primary destination received nothing.
                List<string> destinationShortfalls = new();
                foreach (IGrouping<string, CopyFailure> destinationFailures in copyResult.Failures
                    .GroupBy(failure => failure.DestinationRootPath, StringComparer.OrdinalIgnoreCase))
                {
                    BackupDestinationViewModel? failedDestination = activeDestinations.FirstOrDefault(d =>
                        string.Equals(d.RootPath, destinationFailures.Key, StringComparison.OrdinalIgnoreCase));
                    destinationShortfalls.Add(
                        $"{destinationFailures.Count()} of {unprotectedFiles.Count} files not copied to " +
                        $"'{failedDestination?.Name ?? destinationFailures.Key}'");
                }

                copyFailureText = $"Copy incomplete: {string.Join("; ", destinationShortfalls)}.";
                StatusMessage = $"{copyFailureText} Re-running verification...";

                _logger.Warning(
                    "Copy finished with {FailedFileCount} of {UnprotectedCount} files not copied to every destination " +
                    "({CopiedCount} copied, {SkippedCount} already present): {DestinationShortfalls}",
                    copyResult.FailedFileCount,
                    unprotectedFiles.Count,
                    copyResult.CopiedCount,
                    copyResult.SkippedCount,
                    destinationShortfalls);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.Information(
                "File copy cancelled by user for {FileCount} unprotected files",
                unprotectedFiles.Count);
            SafetyBadgeText = "BACKUP COPY CANCELLED";
            SafetyBadgeColor = "#7F1D1D";
            StatusMessage = "File copy cancelled by user.";
            CurrentProgressPhase = "Cancelled.";
            StateBadgeText = "CANCELLED";
            StateBadgeBackground = "#7F1D1D";
            StateBadgeForeground = "#F87171";
        }
        catch (Exception ex)
        {
            _logger.Error(
                ex,
                "Failed to copy unprotected files to destinations: {Destinations}",
                string.Join(", ", targetPaths));
            SafetyBadgeText = "BACKUP COPY FAILED";
            SafetyBadgeColor = "#7F1D1D";
            StatusMessage = $"Copy error: {ex.Message}";
            StateBadgeText = "ERROR";
            StateBadgeBackground = "#7F1D1D";
            StateBadgeForeground = "#F87171";
        }
        finally
        {
            _elapsedTimer.Stop();
            _operationStopwatch.Stop();
            _etaSmoother.Reset();
            EtaText = _etaSmoother.CurrentEtaText;
            IsCopying = false;
            IsOperationActive = false;
            IsPausing = false;
            IsPaused = false;
            IsCancelling = false;
            ShowCancelConfirmation = false;
            CanPauseResume = false;
            PauseResumeButtonText = "⏸ PAUSE";
            PauseResumeButtonBackground = "#334155";
        }

        if (copySucceeded)
        {
            await VerifyAsync();

            if (copyFailureText is not null)
            {
                StatusMessage = $"{copyFailureText} {StatusMessage}";
            }
        }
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
                StatusMessage = $"Could not open report: {ex.Message}";
            }
        }
    }

    private bool CanExportReport() => _lastSummary is not null && _lastResults.Count > 0 && !IsOperationActive;

    [RelayCommand(CanExecute = nameof(CanExportReport))]
    private async Task ExportReportAsync(string format)
    {
        VerificationSummary? summary = _lastSummary;
        IReadOnlyList<VerificationResultItem> results = _lastResults;
        if (IsOperationActive)
        {
            StatusMessage = "Wait for the current operation to finish before exporting a report.";
            return;
        }

        if (summary is null || results.Count == 0)
        {
            StatusMessage = "No verification results available to export.";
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

        if (!ReferenceEquals(summary, _lastSummary))
        {
            StatusMessage = "Verification results changed before the report was saved. Verify again, then export.";
            return;
        }

        try
        {
            await generator.GenerateReportAsync(summary, results, outputPath);
            LastExportedReportPath = outputPath;
            StatusMessage = $"Audit report exported to: {outputPath}";
            _logger.Information("Audit report exported successfully to {OutputPath}", outputPath);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to export audit report to {OutputPath}", outputPath);
            StatusMessage = $"Export error: {ex.Message}";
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

    private void UpdatePipelineStages(IReadOnlyList<StageProgressInfo> stageInfos)
    {
        lock (_pipelineStagesLock)
        {
            Dictionary<PipelineStageId, StageProgressInfo> incoming = new(stageInfos.Count);
            foreach (StageProgressInfo info in stageInfos)
            {
                incoming[info.Id] = info;
            }

            for (int i = PipelineStages.Count - 1; i >= 0; i--)
            {
                if (i < PipelineStages.Count && !incoming.ContainsKey(PipelineStages[i].StageId))
                {
                    PipelineStages.RemoveAt(i);
                }
            }

            foreach (StageProgressInfo info in stageInfos)
            {
                StageProgressViewModel? existing = null;
                foreach (StageProgressViewModel vm in PipelineStages)
                {
                    if (vm.StageId == info.Id)
                    {
                        existing = vm;
                        break;
                    }
                }

                if (existing is not null)
                {
                    existing.UpdateFrom(info);
                }
                else
                {
                    PipelineStages.Add(new StageProgressViewModel(info));
                }
            }

            OnPropertyChanged(nameof(HasPipelineStages));
        }
    }

    private void SyncDestinationTelemetries(IReadOnlyList<DestinationTelemetryInfo> incoming)
    {
        Dictionary<string, DestinationTelemetryInfo> incomingMap = new(incoming.Count);
        double totalSpeed = 0;
        double maxPct = 0;
        int totalScanFiles = 0;
        long totalScanBytes = 0;
        int totalVerifiedFiles = 0;
        int totalTargetFiles = 0;
        string combinedStatus = "READY";

        foreach (DestinationTelemetryInfo info in incoming)
        {
            incomingMap[info.DestinationId] = info;
            totalSpeed += info.SpeedMbPerSec;
            if (info.Percentage > maxPct)
            {
                maxPct = info.Percentage;
            }

            totalScanFiles += info.ScanFilesCount;
            totalScanBytes += info.ScanBytesCount;
            totalVerifiedFiles += info.VerifiedFiles;
            totalTargetFiles += info.TotalFiles;

            if (info.VerifyStatus is "VERIFYING" or "WRITING")
            {
                combinedStatus = info.VerifyStatus;
            }
            else if (info.VerifyStatus == "PAUSED")
            {
                combinedStatus = "PAUSED";
            }
            else if (info.ScanStatus == "SCANNING" && combinedStatus != "VERIFYING")
            {
                combinedStatus = "SCANNING";
            }
            else if (info.VerifyStatus is "COMPLETE" or "VERIFIED" && combinedStatus == "READY")
            {
                combinedStatus = info.VerifyStatus;
            }
        }

        DestinationCombinedSpeed = Math.Round(totalSpeed, 1);
        DestinationCombinedSpeedFormatted = totalSpeed > 0 ? $"{totalSpeed:F1} MB/s" : "-- MB/s";
        DestinationCombinedPercentage = maxPct;
        DestinationCombinedStatus = combinedStatus;

        DestinationScanSummaryFormatted = totalScanFiles > 0
            ? $"{totalScanFiles:N0} files ({ByteSizeFormatter.Format(totalScanBytes)})"
            : (combinedStatus is "COMPLETE" or "VERIFIED" ? "0 files" : "Scanning...");

        DestinationVerifySummaryFormatted = totalTargetFiles > 0
            ? $"{totalVerifiedFiles:N0} / {totalTargetFiles:N0} ({maxPct:F0}%)"
            : "-- / --";

        lock (_destinationTelemetriesLock)
        {
            for (int i = DestinationTelemetries.Count - 1; i >= 0; i--)
            {
                if (i < DestinationTelemetries.Count && !incomingMap.ContainsKey(DestinationTelemetries[i].DestinationId))
                {
                    DestinationTelemetries.RemoveAt(i);
                }
            }

            foreach (DestinationTelemetryInfo info in incoming)
            {
                DestinationTelemetryViewModel? existing = null;
                foreach (DestinationTelemetryViewModel vm in DestinationTelemetries)
                {
                    if (vm.DestinationId == info.DestinationId)
                    {
                        existing = vm;
                        break;
                    }
                }

                if (existing is not null)
                {
                    existing.UpdateFrom(info);
                }
                else
                {
                    DestinationTelemetries.Add(new DestinationTelemetryViewModel(info));
                }
            }

            HasDestinationTelemetries = DestinationTelemetries.Count > 0;
        }
    }

    public void Dispose()
    {
        _searchDebounceTimer?.Stop();
        _elapsedTimer.Stop();
        _driveDetector.DriveChanged -= OnDriveChanged;
        _driveDetector.Dispose();
        _cts?.Dispose();
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        InspectorThumbnail?.Dispose();
    }
}
