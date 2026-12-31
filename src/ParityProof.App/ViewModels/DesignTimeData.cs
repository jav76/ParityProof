using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using ParityProof.App.Operations;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
using ParityProof.Engine.Matching;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Sample results for the XAML previewer. The app never uses them.
/// </summary>
internal static class DesignTimeData
{
    private const string CARD_PATH = "/media/EOS_DIGITAL";

    private static readonly string[] _backupPaths =
    [
        "/media/Studio SSD",
        "/media/Travel drive"
    ];

    // One status per backup.
    private static readonly (string Name, MediaCategory Category, long Length, MediaStatus[] Statuses)[] _files =
    [
        ("IMG_0001.CR3", MediaCategory.PhotoRaw, 47_185_920, [MediaStatus.Verified, MediaStatus.Verified]),
        ("IMG_0001.JPG", MediaCategory.PhotoStandard, 9_437_184, [MediaStatus.Verified, MediaStatus.Verified]),
        ("IMG_0002.CR3", MediaCategory.PhotoRaw, 45_088_768, [MediaStatus.Verified, MediaStatus.Missing]),
        ("IMG_0003.CR3", MediaCategory.PhotoRaw, 48_234_496, [MediaStatus.Missing, MediaStatus.Missing]),
        ("IMG_0004.CR3", MediaCategory.PhotoRaw, 46_137_344, [MediaStatus.Verified, MediaStatus.Corrupt]),
        ("IMG_0005.CR3", MediaCategory.PhotoRaw, 47_185_920, [MediaStatus.Verified, MediaStatus.Verified])
    ];

    public static MainViewModel MainViewModel => CreateMainViewModel();

    public static SetupViewModel Setup => CreateMainViewModel().Setup;

    public static InspectorViewModel Inspector
    {
        get
        {
            MainViewModel viewModel = CreateMainViewModel();
            viewModel.SelectedMediaItem = viewModel.AllItems.First(item => item.OverallStatus == FileOverallStatus.Corrupt);
            return viewModel.Inspector;
        }
    }

    public static MainViewModel Running => CreateRunning(CreateCheck(OperationState.Running));

    public static MainViewModel Scanning => CreateRunning(CreateScan());

    public static MainViewModel Pausing => CreateRunning(CreateCheck(OperationState.Pausing));

    public static MainViewModel Paused => CreateRunning(CreateCheck(OperationState.Paused));

    public static MainViewModel Cancelling => CreateRunning(CreateCheck(OperationState.Cancelling));

    public static MainViewModel Copying => CreateRunning(CreateCopy());

    /// <summary>
    /// A check of 1,169 files that is at file 412 and has found 20 missing files and a corrupt one on the travel drive.
    /// </summary>
    internal static OperationSnapshot CreateCheck(OperationState state) => new(
        state,
        OperationKind.Verification,
        new OperationProgress(
            CurrentFile: "DCIM/100EOSR5/IMG_0412.CR3",
            Phase: OperationPhase.ProcessingFiles,
            FilesDone: 412,
            FilesTotal: 1169,
            BytesDone: 20_401_094_656,
            BytesTotal: 61_203_283_968,
            MegabytesPerSecond: 412.6,
            TimeLeft: TimeSpan.FromSeconds(130),
            IsPaused: state == OperationState.Paused)
        {
            LiveResults = CreateLiveResults()
        },
        [
            new DriveReading(DriveReading.CARD_ID, "Card", "COMPLETE", 1169, "HASHING", 206.3),
            new DriveReading("ssd", "Studio SSD", "COMPLETE", 1204, "VERIFYING", 181.7),
            new DriveReading("travel", "Travel drive", "COMPLETE", 1169, "VERIFYING", 42.4)
        ],
        TimeSpan.FromSeconds(65),
        Error: null);

    /// <summary>
    /// The first part of a check, while the number of files is not known.
    /// </summary>
    internal static OperationSnapshot CreateScan() => new(
        OperationState.Running,
        OperationKind.Verification,
        new OperationProgress(CurrentFile: "DCIM/100EOSR5", Phase: OperationPhase.LookingForFiles, FilesDone: 640),
        [
            new DriveReading(DriveReading.CARD_ID, "Card", "SCANNING", 640, "PENDING", 0),
            new DriveReading("ssd", "Studio SSD", "SCANNING", 520, "PENDING", 0),
            new DriveReading("travel", "Travel drive", "PENDING", 0, "PENDING", 0)
        ],
        TimeSpan.FromSeconds(3),
        Error: null);

    internal static OperationSnapshot CreateCopy() => new(
        OperationState.Running,
        OperationKind.BackupCopy,
        new OperationProgress(
            CurrentFile: "DCIM/100EOSR5/IMG_0641.CR3",
            Phase: OperationPhase.ProcessingFiles,
            FilesDone: 12,
            FilesTotal: 177,
            BytesDone: 566_231_040,
            BytesTotal: 8_351_907_840,
            CurrentFileBytesDone: 12_582_912,
            CurrentFileBytesTotal: 47_185_920,
            MegabytesPerSecond: 96.4,
            TimeLeft: TimeSpan.FromSeconds(77)),
        [
            new DriveReading(DriveReading.CARD_ID, "Card", "COMPLETE", 177, "READING", 96.4),
            new DriveReading("ssd", "Studio SSD", "COMPLETE", 177, "WRITING", 96.4),
            new DriveReading("travel", "Travel drive", "COMPLETE", 177, "WRITING", 96.4)
        ],
        TimeSpan.FromSeconds(6),
        Error: null);

    private static LiveResults CreateLiveResults()
    {
        BackupDestination[] backups = [new("ssd", "Studio SSD", _backupPaths[0]), new("travel", "Travel drive", _backupPaths[1])];
        List<MediaFile> files = Enumerable.Range(1, 1169)
            .Select(number => CreateFile($"IMG_{number:0000}.CR3", MediaCategory.PhotoRaw, 47_185_920))
            .ToList();
        LiveResults results = new(backups, MainViewModel.CARD_MAP_CELL_COUNT);
        results.Add(new VerificationProgress(string.Empty, 412, files.Count, 0, 0, string.Empty)
        {
            Files = files,
            FinishedFiles = Enumerable.Range(0, 412)
                .Select(index => new FinishedFile(index, new VerificationResultItem(files[index], new()
                {
                    ["ssd"] = new FileMatchStatus("ssd", _backupPaths[0], MediaStatus.Verified),
                    ["travel"] = new FileMatchStatus("travel", _backupPaths[1], index switch
                    {
                        >= 120 and < 140 => MediaStatus.Missing,
                        300 => MediaStatus.Corrupt,
                        _ => MediaStatus.Verified
                    })
                })))
                .ToList()
        });
        return results;
    }

    private static MainViewModel CreateRunning(OperationSnapshot snapshot)
    {
        MainViewModel viewModel = CreateMainViewModel();
        viewModel.Run.AreDetailsShown = true;
        viewModel.ShowOperation(snapshot);
        return viewModel;
    }

    private static MainViewModel CreateMainViewModel()
    {
        NoServices none = new();
        SetupViewModel setup = new(none, none, none)
        {
            DoesCardFolderExist = _ => true,
            SourcePath = CARD_PATH
        };
        MainViewModel viewModel = new(none, new DuplicateScan(none), none, setup, none, none);
        foreach (string backupPath in _backupPaths)
        {
            setup.AddDestination(backupPath);
        }

        List<VerificationResultItem> results = _files
            .Select(file => CreateResult(file.Name, file.Category, file.Length, file.Statuses, setup.Destinations))
            .ToList();
        VerificationSummary summary = new(
            TimestampUtc: DateTime.UtcNow,
            SourcePath: CARD_PATH,
            Mode: VerificationMode.Quick,
            TotalFiles: results.Count,
            TotalBytes: results.Sum(item => item.SourceFile.FileLength),
            FullyVerifiedFiles: results.Count(item => item.OverallStatus == FileOverallStatus.Verified),
            PartiallyVerifiedFiles: results.Count(item => item.OverallStatus == FileOverallStatus.Partial),
            MissingFiles: results.Count(item => item.OverallStatus == FileOverallStatus.Missing),
            CorruptFiles: results.Count(item => item.OverallStatus == FileOverallStatus.Corrupt),
            SafetyStatus: OverallSafetyStatus.UnsafeToFormat,
            Duration: TimeSpan.FromSeconds(41));
        viewModel.ApplyVerificationResults(
            summary,
            results,
            ParityMap.Build(
                results,
                setup.Destinations.Select(backup => backup.ToModel()).ToList(),
                MainViewModel.CARD_MAP_CELL_COUNT),
            scannedDuplicates: false,
            connectedBackupCount: 0,
            new BackupCoverage(setup.Destinations.Select(backup => backup.ToModel()).ToList(), [], []));
        return viewModel;
    }

    private static VerificationResultItem CreateResult(
        string name,
        MediaCategory category,
        long length,
        IReadOnlyList<MediaStatus> statuses,
        IReadOnlyList<BackupDestinationViewModel> backups)
    {
        return new VerificationResultItem(
            CreateFile(name, category, length),
            backups
                .Select((backup, index) => new FileMatchStatus(backup.Id, backup.RootPath, statuses[index]))
                .ToDictionary(status => status.DestinationId));
    }

    private static MediaFile CreateFile(string name, MediaCategory category, long length)
    {
        string relativePath = $"DCIM/100EOSR5/{name}";
        return new MediaFile(
            relativePath,
            Path.Combine(CARD_PATH, relativePath),
            length,
            new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            category);
    }

    /// <summary>
    /// Nothing can be started in the previewer, and it must not watch drives or open the cache of the user.
    /// </summary>
    private sealed class NoServices :
        IVerificationEngine,
        IDuplicateAnalyzer,
        IMediaCopier,
        IDriveDetector,
        IVolumeIdentifier,
        IFolderPicker,
        IMediaDetailsReader,
        IReportFilePicker
    {
        public event EventHandler<DriveNotificationEventArgs>? DriveChanged
        {
            add { }
            remove { }
        }

        public string? GetVolumeId(string realPath) => null;

        public void Start()
        {
        }

        public void Stop()
        {
        }

        public void Dispose()
        {
        }

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public Task<string?> PickReportFileAsync(IReportGenerator generator) => Task.FromResult<string?>(null);

        public Task<ExifMetadataInfo> ReadMetadataAsync(string filePath, CancellationToken cancellationToken) =>
            Task.FromResult(new ExifMetadataInfo(
                CameraMake: "Canon",
                CameraModel: "Canon EOS R5",
                LensModel: "RF24-70mm F2.8 L IS USM",
                DateTimeOriginal: "2026:01:01 12:00:00",
                Dimensions: "8192 × 5464",
                Iso: "ISO 400",
                ExposureTime: "1/250s",
                FNumber: "f/2.8",
                FocalLength: "50mm",
                HasExif: true));

        public Task<Bitmap?> ReadPreviewAsync(string filePath, CancellationToken cancellationToken) =>
            Task.FromResult<Bitmap?>(null);

        public Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
            string sourcePath,
            IReadOnlyList<BackupDestination> destinations,
            VerificationMode mode,
            FilterPreset filterPreset,
            IProgress<VerificationProgress>? progress = null,
            CancellationToken cancellationToken = default,
            PauseToken pauseToken = default,
            bool scanDuplicates = false) => throw new NotSupportedException();

        public Task<DuplicateAnalysisResult> AnalyzeDuplicatesAsync(
            IReadOnlyList<MediaFile> sourceFiles,
            IReadOnlyList<BackupDestination> destinations,
            IReadOnlyDictionary<string, IReadOnlyList<MediaFile>> destinationFiles,
            VerificationMode mode,
            IProgress<VerificationProgress>? progress = null,
            CancellationToken cancellationToken = default,
            PauseToken pauseToken = default) => throw new NotSupportedException();

        public Task<CopyBatchResult> CopyMissingFilesAsync(
            IReadOnlyList<MediaFile> missingFiles,
            string destinationRootPath,
            IProgress<CopyProgressInfo>? progress = null,
            CancellationToken cancellationToken = default,
            PauseToken pauseToken = default,
            CheckFindings? findings = null) => throw new NotSupportedException();

        public Task<CopyBatchResult> CopyMissingFilesAsync(
            IReadOnlyList<MediaFile> missingFiles,
            IReadOnlyList<string> destinationRootPaths,
            IProgress<CopyProgressInfo>? progress = null,
            CancellationToken cancellationToken = default,
            PauseToken pauseToken = default,
            CheckFindings? findings = null) => throw new NotSupportedException();
    }
}
