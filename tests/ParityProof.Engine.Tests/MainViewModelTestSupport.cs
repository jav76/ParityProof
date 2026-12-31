using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Transfer;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Runs a test body on a single pumping thread so Progress callbacks and await continuations are
/// delivered in order, the same way the Avalonia UI thread delivers them in the app.
/// </summary>
internal static class UiThreadSimulator
{
    public static void Run(Action testBody) => Run(() =>
    {
        testBody();
        return Task.CompletedTask;
    });

    public static void Run(Func<Task> testBody)
    {
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        PumpingSynchronizationContext context = new();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            Task bodyTask = testBody();
            bodyTask.ContinueWith(_ => context.Complete(), TaskScheduler.Default);
            context.RunUntilComplete();
            bodyTask.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private sealed class PumpingSynchronizationContext : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _queue.Add((d, state));
            }
            catch (InvalidOperationException)
            {
                // The test body already finished; late callbacks have nothing left to update.
            }
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            throw new NotSupportedException("Synchronous dispatch is not supported by the test UI thread.");
        }

        public override SynchronizationContext CreateCopy() => this;

        public void Complete() => _queue.CompleteAdding();

        public void RunUntilComplete()
        {
            foreach ((SendOrPostCallback callback, object? state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }
    }
}

internal static class OperationPauser
{
    public const int MAX_ATTEMPTS = 20;

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Starts an operation, pauses it, and returns its still-running task.
    /// </summary>
    /// <remarks>
    /// Operations on a few small files can finish before the pause request reaches them, and a finished copy goes
    /// straight on to verification, which is then paused instead. Both are correct, so the operation is tried again.
    /// One that neither pauses nor finishes is stuck, and times out. <paramref name="prepareAsync"/> runs before
    /// every attempt.
    /// </remarks>
    public static async Task<Task> StartAndPauseAsync(
        MainViewModel vm,
        string pausedHeadline,
        Func<Task> prepareAsync,
        Func<Task> startAsync)
    {
        for (int attempt = 0; attempt < MAX_ATTEMPTS; attempt++)
        {
            await prepareAsync();

            TaskCompletionSource paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
            {
                if (vm.Run.Display.IsPaused)
                {
                    paused.TrySetResult();
                }
            }

            vm.Run.PropertyChanged += OnPropertyChanged;
            Task run = startAsync();
            vm.RequestPauseResumeCommand.Execute(null);
            await Task.WhenAny(paused.Task, run).WaitAsync(_timeout);
            vm.Run.PropertyChanged -= OnPropertyChanged;

            if (vm.Run.Display.IsPaused && vm.Run.Display.Headline == pausedHeadline)
            {
                return run;
            }

            if (!run.IsCompleted)
            {
                vm.ConfirmCancelCommand.Execute(null);
                await run.WaitAsync(_timeout);
            }
        }

        throw new InvalidOperationException($"'{pausedHeadline}' was not reached in {MAX_ATTEMPTS} attempts.");
    }
}

/// <summary>
/// Lets a test hold an operation open to cancel it or fail it deterministically instead of racing a fast
/// run over a handful of files.
/// </summary>
internal sealed class OperationGate
{
    private TaskCompletionSource? _pending;

    public Exception? FailureToThrow { get; set; }

    public void Close()
    {
        _pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Open()
    {
        TaskCompletionSource? pending = _pending;
        _pending = null;
        pending?.TrySetResult();
    }

    public async Task PassAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource? pending = _pending;
        if (pending is not null)
        {
            await pending.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (FailureToThrow is not null)
        {
            throw FailureToThrow;
        }
    }
}

/// <summary>
/// Real verifier between two gates. <see cref="Gate"/> holds or fails it before it starts. <see cref="FinishGate"/>
/// holds it after the last file and ignores cancellation, so a test can cancel exactly as a verification finishes.
/// </summary>
internal sealed class GatedVerificationEngine : IVerificationEngine
{
    private readonly MultiDestinationVerifier _inner;
    private readonly TaskCompletionSource<IProgress<VerificationProgress>> _finishing =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GatedVerificationEngine(IDuplicateAnalyzer duplicateAnalyzer)
    {
        _inner = new MultiDestinationVerifier(cache: null, duplicateAnalyzer: duplicateAnalyzer);
    }

    public OperationGate Gate { get; } = new();

    public OperationGate FinishGate { get; } = new();

    /// <summary>
    /// Completes with the caller's progress sink once the first run has checked every file.
    /// </summary>
    public Task<IProgress<VerificationProgress>> Finishing => _finishing.Task;

    public int RunCount { get; private set; }

    public async Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
        string sourcePath,
        IReadOnlyList<BackupDestination> destinations,
        VerificationMode mode,
        FilterPreset filterPreset,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        bool scanDuplicates = false)
    {
        RunCount++;
        await Gate.PassAsync(cancellationToken).ConfigureAwait(false);

        (VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results) verified =
            await _inner.VerifyAsync(
                sourcePath,
                destinations,
                mode,
                filterPreset,
                progress,
                cancellationToken,
                pauseToken,
                scanDuplicates).ConfigureAwait(false);

        _finishing.TrySetResult(progress!);
        await FinishGate.PassAsync(CancellationToken.None).ConfigureAwait(false);
        return verified;
    }
}

/// <summary>
/// Real duplicate analyzer between two gates, for holding a duplicate audit open. The harness uses it for the
/// standalone audit and for "scan for duplicates during verification". <see cref="Entered"/> completes with the
/// caller's progress sink when the analyzer is first called, before <see cref="Gate"/>. <see cref="FinishGate"/>
/// holds it after the last file and ignores cancellation, so a test can cancel exactly as an audit finishes.
/// </summary>
internal sealed class GatedDuplicateAnalyzer : IDuplicateAnalyzer
{
    private readonly IDuplicateAnalyzer _inner;
    private readonly TaskCompletionSource<IProgress<VerificationProgress>?> _entered =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _finishing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GatedDuplicateAnalyzer(IDuplicateAnalyzer inner)
    {
        _inner = inner;
    }

    public OperationGate Gate { get; } = new();

    public OperationGate FinishGate { get; } = new();

    public Task<IProgress<VerificationProgress>?> Entered => _entered.Task;

    public Task Finishing => _finishing.Task;

    public VerificationMode? LastMode { get; private set; }

    public IReadOnlyList<MediaFile> LastSourceFiles { get; private set; } = Array.Empty<MediaFile>();

    public async Task<DuplicateAnalysisResult> AnalyzeDuplicatesAsync(
        IReadOnlyList<MediaFile> sourceFiles,
        IReadOnlyList<BackupDestination> destinations,
        IReadOnlyDictionary<string, IReadOnlyList<MediaFile>> destinationFiles,
        VerificationMode mode,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default)
    {
        LastMode = mode;
        LastSourceFiles = sourceFiles;
        _entered.TrySetResult(progress);
        await Gate.PassAsync(cancellationToken).ConfigureAwait(false);

        DuplicateAnalysisResult result = await _inner.AnalyzeDuplicatesAsync(
            sourceFiles,
            destinations,
            destinationFiles,
            mode,
            progress,
            cancellationToken,
            pauseToken).ConfigureAwait(false);

        _finishing.TrySetResult();
        await FinishGate.PassAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }
}

/// <summary>
/// Real copier between two gates. <see cref="Gate"/> holds or fails the copy before the first file.
/// <see cref="FinishGate"/> holds it after the last file and ignores cancellation, so a test can cancel or pause
/// exactly as a copy finishes.
/// </summary>
internal sealed class GatedMediaCopier : IMediaCopier
{
    private readonly MediaCopier _inner = new();
    private readonly TaskCompletionSource<IProgress<CopyProgressInfo>?> _entered =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _finishing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public OperationGate Gate { get; } = new();

    public OperationGate FinishGate { get; } = new();

    /// <summary>
    /// Completes with the caller's progress sink when the first copy starts, before <see cref="Gate"/>.
    /// </summary>
    public Task<IProgress<CopyProgressInfo>?> Entered => _entered.Task;

    public Task Finishing => _finishing.Task;

    /// <summary>
    /// Every file fails to reach this backup, while the others are copied.
    /// </summary>
    public string? UnwritableDestination { get; set; }

    /// <summary>
    /// Replaces the failures in the result. The files are still copied.
    /// </summary>
    public Func<IReadOnlyList<MediaFile>, IReadOnlyList<CopyFailure>>? ScriptedFailures { get; set; }

    public Task<CopyBatchResult> CopyMissingFilesAsync(
        IReadOnlyList<MediaFile> missingFiles,
        string destinationRootPath,
        IProgress<CopyProgressInfo>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        CheckFindings? findings = null) =>
        CopyMissingFilesAsync(missingFiles, new[] { destinationRootPath }, progress, cancellationToken, pauseToken, findings);

    public async Task<CopyBatchResult> CopyMissingFilesAsync(
        IReadOnlyList<MediaFile> missingFiles,
        IReadOnlyList<string> destinationRootPaths,
        IProgress<CopyProgressInfo>? progress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default,
        CheckFindings? findings = null)
    {
        _entered.TrySetResult(progress);
        await Gate.PassAsync(cancellationToken).ConfigureAwait(false);

        CopyBatchResult result = await _inner.CopyMissingFilesAsync(
            missingFiles,
            destinationRootPaths.Where(path => path != UnwritableDestination).ToList(),
            progress,
            cancellationToken,
            pauseToken,
            findings).ConfigureAwait(false);

        _finishing.TrySetResult();
        await FinishGate.PassAsync(CancellationToken.None).ConfigureAwait(false);

        if (ScriptedFailures is not null)
        {
            IReadOnlyList<CopyFailure> failures = ScriptedFailures(missingFiles);
            return result with
            {
                Failures = failures,
                FailedFileCount = failures.Select(failure => failure.RelativePath).Distinct().Count()
            };
        }

        if (UnwritableDestination is null)
        {
            return result;
        }

        return new CopyBatchResult(
            CopiedCount: 0,
            SkippedCount: 0,
            FailedFileCount: missingFiles.Count,
            RenamedCopyCount: 0,
            Failures: missingFiles
                .Select(file => new CopyFailure(file.RelativePath, file.FullPath, UnwritableDestination, "Read-only drive"))
                .ToList());
    }
}

/// <summary>
/// A MainViewModel on the real engine, without a cache and without drive detection. Tests replace only the parts
/// they need to control.
/// </summary>
internal static class TestViewModel
{
    public static MainViewModel Create(
        IVerificationEngine? engine = null,
        IDuplicateAnalyzer? duplicateAnalyzer = null,
        IMediaCopier? copier = null,
        IDriveDetector? driveDetector = null,
        IVolumeIdentifier? volumeIdentifier = null,
        IReportFilePicker? reportFilePicker = null) => new(
        engine ?? new MultiDestinationVerifier(),
        new DuplicateScan(duplicateAnalyzer ?? new DuplicateAnalyzer()),
        copier ?? new MediaCopier(),
        new SetupViewModel(
            driveDetector ?? new ScriptedDriveDetector(),
            volumeIdentifier ?? new ScriptedVolumeIdentifier(),
            new ScriptedFolderPicker()),
        new MediaDetailsReader(),
        reportFilePicker ?? new ScriptedReportFilePicker());
}

internal static class BackupReadings
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Waits until the last look at every backup folder is shown. A look that follows from a drive event runs on the
    /// dispatcher, so its queue has to be emptied too.
    /// </summary>
    public static async Task WaitAsync(SetupViewModel setup)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (setup.Destinations.Any(backup => backup.IsBeingRead))
        {
            Assert.True(watch.Elapsed < _timeout, "A backup folder was not read in time.");
            await Task.Delay(5);
            Dispatcher.CurrentDispatcher.RunJobs();
        }
    }

    public static Task WaitAsync(MainViewModel vm) => WaitAsync(vm.Setup);
}

/// <summary>
/// Temp card and backup directories plus a MainViewModel wired to the real verifier, duplicate analyzer and
/// copier, each behind a gate.
/// </summary>
internal sealed class VerdictTestHarness : IDisposable
{
    private const int PHOTO_SIZE_BYTES = 64 * 1024;

    private readonly Dictionary<string, byte[]> _photoContents = new(StringComparer.Ordinal);

    public VerdictTestHarness()
    {
        RootDir = Path.Combine(Path.GetTempPath(), "ParityProof_VerdictState_" + Guid.NewGuid().ToString("N"));
        CardDir = Path.Combine(RootDir, "EOS_DIGITAL");
        BackupDir = Path.Combine(RootDir, "ssd");
        Directory.CreateDirectory(CardDir);
        Directory.CreateDirectory(BackupDir);

        DuplicateAudit = new GatedDuplicateAnalyzer(new DuplicateAnalyzer());
        Engine = new GatedVerificationEngine(DuplicateAudit);
        ViewModel = TestViewModel.Create(Engine, DuplicateAudit, Copier, Drives, Volumes, ReportFilePicker);
    }

    public string RootDir { get; }

    public string CardDir { get; }

    public string BackupDir { get; }

    public GatedVerificationEngine Engine { get; }

    public GatedDuplicateAnalyzer DuplicateAudit { get; }

    public ScriptedReportFilePicker ReportFilePicker { get; } = new();

    public GatedMediaCopier Copier { get; } = new();

    public ScriptedDriveDetector Drives { get; } = new();

    public ScriptedVolumeIdentifier Volumes { get; } = new();

    public MainViewModel ViewModel { get; }

    public void ChangeDrive(string drivePath, DriveEventType eventType)
    {
        Drives.Raise(drivePath, eventType);
        Dispatcher.CurrentDispatcher.RunJobs();
    }

    public string CreateDirectory(string name)
    {
        string path = Path.Combine(RootDir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public void WritePhoto(string directory, string fileName)
    {
        if (!_photoContents.TryGetValue(fileName, out byte[]? content))
        {
            content = new byte[PHOTO_SIZE_BYTES];
            Random.Shared.NextBytes(content);
            _photoContents[fileName] = content;
        }

        File.WriteAllBytes(Path.Combine(directory, fileName), content);
    }

    public void WriteBackedUpPhoto(string fileName)
    {
        WritePhoto(CardDir, fileName);
        WritePhoto(BackupDir, fileName);
    }

    public async Task VerifySafeCardAsync()
    {
        WriteBackedUpPhoto("IMG_0001.JPG");
        ViewModel.Setup.SourcePath = CardDir;
        ViewModel.Setup.AddDestination(BackupDir);

        await ViewModel.VerifyCommand.ExecuteAsync(null);

        AssertSafeIsShown(ViewModel);
        Assert.True(ViewModel.HasResults);
        Assert.True(ViewModel.ExportReportCommand.CanExecute("html"));
    }

    /// <summary>
    /// Adds a photo that no backup has yet and verifies, so there is always something to copy.
    /// </summary>
    public async Task VerifyCardWithNewPhotoAsync()
    {
        WritePhoto(CardDir, $"{Guid.NewGuid():N}.JPG");
        await ViewModel.VerifyCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// The window shows the operation in place of the verdict while one runs, so both are checked.
    /// </summary>
    public static void AssertSafeIsShown(MainViewModel vm)
    {
        Assert.False(vm.IsOperationActive);
        Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
    }

    public static void AssertNotice(MainViewModel vm, NoticeSeverity severity, string messageStart)
    {
        Assert.NotNull(vm.Notice);
        Assert.Equal(severity, vm.Notice.Severity);
        Assert.StartsWith(messageStart, vm.Notice.Message);
    }

    public void AssertVerdictCleared()
    {
        MainViewModel vm = ViewModel;
        Assert.False(vm.HasResults);
        Assert.False(vm.HasUnprotectedFiles);
        Assert.False(vm.CanStartCopy);
        Assert.NotEqual(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        Assert.Null(vm.LastVerificationSummary);
        Assert.Empty(vm.AllItems);
        Assert.Empty(vm.FilteredItems);
        Assert.Equal(0, vm.TotalFiles);
        Assert.Equal(0, vm.VerifiedCount);
        Assert.False(vm.ExportReportCommand.CanExecute("html"));
        Assert.False(vm.HasExportedReport);
    }

    public void Dispose()
    {
        ViewModel.Dispose();
        try
        {
            if (Directory.Exists(RootDir))
            {
                Directory.Delete(RootDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
