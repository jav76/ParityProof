using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// The lifecycle of a standalone duplicate scan. Pausing and refused second operations are covered for every kind of
/// operation in <see cref="MainViewModelOperationStateTests"/> and <see cref="MainViewModelSessionTests"/>.
/// </summary>
public sealed class MainViewModelDuplicateScanSessionTests
{
    private const string PHOTO = "IMG_0001.JPG";
    private const string RUNNING_HEADLINE = "Duplicate scan in progress";
    private const string CANCELLED_NOTICE = "Duplicate scan cancelled by user.";
    private const long MEGABYTE = 1024 * 1024;

    private const string NO_DURATION = "--:--";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void StartingAScan_ShowsItsOwnTexts()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.DuplicateAudit.Gate.Close();

            Task scan = vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.True(vm.IsOperationActive);
            Assert.Equal("DUPLICATE STORAGE AUDIT", vm.OperationTitle);
            Assert.Equal(RUNNING_HEADLINE, vm.OperationHeadline);
            Assert.Equal("Scanning destination directories for duplicate media...", vm.OperationStatusText);
            Assert.Equal("Scanning Destination Directories...", vm.CurrentProgressPhase);
            Assert.Equal("Traversing destination file trees...", vm.CurrentFileDetailText);
            Assert.Equal("Scanning destinations...", vm.BatchProgressSummaryText);
            Assert.Equal("0 files", vm.FilesCounterText);
            Assert.Equal("-- MB/s", vm.ThroughputText);

            harness.DuplicateAudit.Gate.Open();
            await scan.WaitAsync(_timeout);
        });
    }

    [Fact]
    public void ScanProgress_IsMeasuredInBytes()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            (Task scan, IProgress<VerificationProgress> progress) = await StartHeldScanAsync(harness);

            progress.Report(Report("Quick Scan", files: 1, totalFiles: 4, bytes: 3 * MEGABYTE, totalBytes: 4 * MEGABYTE));
            await Task.Yield();

            Assert.Equal(75, vm.BatchProgressPercentage);
            Assert.Equal("75% (3.0 MB / 4.0 MB)", vm.BatchProgressSummaryText);
            Assert.Equal("1 / 4", vm.FilesCounterText);

            harness.DuplicateAudit.Gate.Open();
            await scan.WaitAsync(_timeout);
        });
    }

    [Fact]
    public void FolderBeingScanned_IsShownWithoutAPrefix()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            (Task scan, IProgress<VerificationProgress> progress) = await StartHeldScanAsync(harness);

            progress.Report(Report("Indexing", currentFile: "DCIM/100CANON"));
            await Task.Yield();

            Assert.Equal("DCIM/100CANON", vm.CurrentFileDetailText);

            harness.DuplicateAudit.Gate.Open();
            await scan.WaitAsync(_timeout);
        });
    }

    [Fact]
    public void Scan_UsesTheSelectedModeAndPreset()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            harness.WriteBackedUpPhoto("CLIP_0001.MP4");
            harness.WriteBackedUpPhoto("IMG_0001.XMP");
            vm.Setup.SelectedMode = VerificationMode.Full;
            vm.Setup.SelectedPreset = FilterPreset.PhotosAndVideos;

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.Equal(VerificationMode.Full, harness.DuplicateAudit.LastMode);
            Assert.Equal(
                new[] { "CLIP_0001.MP4", PHOTO },
                harness.DuplicateAudit.LastSourceFiles.Select(file => file.RelativePath).Order());
        });
    }

    [Fact]
    public void CompletedScan_ShowsItsOutcome()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            AddDuplicateToBackup(harness);
            harness.DuplicateAudit.FinishGate.Close();
            (Task scan, IProgress<VerificationProgress> progress) = await StartHeldScanAsync(harness);
            harness.DuplicateAudit.Gate.Open();
            await harness.DuplicateAudit.Finishing.WaitAsync(_timeout);
            progress.Report(Report("Quick Scan", files: 3, totalFiles: 4));
            await Task.Yield();
            Assert.Equal(75, vm.BatchProgressPercentage);
            harness.DuplicateAudit.FinishGate.Open();

            await scan.WaitAsync(_timeout);

            Assert.Equal("FINISHED", vm.StateBadgeText);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Duplicate scan complete: 1 duplicate found.");
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.Equal(100, vm.BatchProgressPercentage);
            Assert.Equal("1 duplicate groups found", vm.BatchProgressSummaryText);
            Assert.NotEqual(NO_DURATION, vm.DurationFormatted);
            Assert.True(vm.IsDuplicatesTabActive);
        });
    }

    // An empty analysis in the report would read as "no duplicates".
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScanWithEveryBackupMissing_SaysNothingWasChecked(bool hasVerdict)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await SetUpAsync(harness, hasVerdict);
            Directory.Delete(harness.BackupDir, recursive: true);

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.False(harness.DuplicateAudit.Entered.IsCompleted);
            Assert.Equal("ssd is not connected.", vm.BackupQuestion?.Message);
            Assert.False(vm.BackupQuestion?.CanTurnOff);
            AssertNoDuplicateResults(vm);
            Assert.Equal(hasVerdict ? SafetyVerdictKind.InputsChanged : SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryBackupGoneDuringTheScan_SaysNothingWasChecked(bool hasVerdict)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await SetUpAsync(harness, hasVerdict);
            (Task scan, _) = await StartHeldScanAsync(harness);
            Directory.Delete(harness.BackupDir, recursive: true);
            harness.DuplicateAudit.Gate.Open();
            await scan.WaitAsync(_timeout);

            Assert.Equal("Duplicates not checked", vm.BatchProgressSummaryText);
            AssertNoDuplicateResults(vm);
            Assert.Equal(NoticeSeverity.Warning, vm.Notice?.Severity);
            await BackupReadings.WaitAsync(vm);
            Assert.Equal(hasVerdict ? SafetyVerdictKind.InputsChanged : SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void CancellingAPausedScan_LeavesNothingPaused()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            (Task scan, IProgress<VerificationProgress> progress) = await StartHeldScanAsync(harness);
            vm.RequestPauseResumeCommand.Execute(null);
            progress.Report(Report("Quick Scan", isPaused: true));
            await Task.Yield();
            Assert.True(vm.IsPaused);

            vm.ConfirmCancelCommand.Execute(null);
            await scan.WaitAsync(_timeout);

            Assert.False(vm.IsPaused);
            Assert.Equal("Pause", vm.PauseResumeButtonText);
            Assert.Equal("Cancelled.", vm.CurrentProgressPhase);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, CANCELLED_NOTICE);
        });
    }

    [Fact]
    public void ResultsFromTheLastScan_AreGoneWhileTheNextOneRuns()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await VerifyAndFindADuplicateAsync(harness);
            harness.DuplicateAudit.Gate.Close();

            Task scan = harness.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
            AssertNoDuplicateResults(harness.ViewModel);

            harness.DuplicateAudit.Gate.Open();
            await scan.WaitAsync(_timeout);

            Assert.Equal(DuplicateState.HasGroups, harness.ViewModel.DuplicateState);
            Assert.NotNull(harness.ViewModel.LastVerificationSummary?.DuplicateAnalysis);
            AssertSafeVerdictIsShown(harness.ViewModel);
        });
    }

    [Theory]
    [InlineData("no source")]
    [InlineData("no destination")]
    [InlineData("no enabled destination")]
    public void InvalidStart_OnlySaysWhatIsMissing(string problem)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            switch (problem)
            {
                case "no source":
                    vm.Setup.SourcePath = string.Empty;
                    break;
                case "no destination":
                    vm.Setup.Destinations.Clear();
                    break;
                default:
                    vm.Setup.Destinations[0].IsEnabled = false;
                    break;
            }

            List<string?> changes = RecordChanges(vm);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.Empty(changes);
            (string? Card, string? Backups) expected = problem switch
            {
                "no source" => ("Choose the card or its folder first.", null),
                "no destination" => (null, "Add at least one backup first."),
                _ => (null, "Turn on at least one backup first.")
            };
            Assert.Equal(expected, (vm.Setup.CardProblem, vm.Setup.BackupsProblem));
        });
    }

    [Fact]
    public void CancelConfirmedAsTheAnalyzerFinishes_KeepsTheVerdictButNoDuplicates()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            await harness.VerifySafeCardAsync();
            AddDuplicateToBackup(harness);
            harness.DuplicateAudit.FinishGate.Close();
            Task scan = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            await harness.DuplicateAudit.Finishing.WaitAsync(_timeout);

            vm.RequestCancelCommand.Execute(null);
            vm.ConfirmCancelCommand.Execute(null);
            Assert.Equal("Cancelling...", vm.OperationHeadline);
            harness.DuplicateAudit.FinishGate.Open();
            await scan.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, CANCELLED_NOTICE);
            Assert.Equal("CANCELLED", vm.StateBadgeText);
            AssertNoDuplicateResults(vm);
            AssertSafeVerdictIsShown(vm);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationNobodyAskedFor_ShowsAFailureAndKeepsTheVerdict(bool hasVerdict)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await SetUpAsync(harness, hasVerdict);
            harness.DuplicateAudit.Gate.FailureToThrow = new OperationCanceledException("The drive did not answer");

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Error, "Duplicate scan failed: The drive did not answer");
            Assert.Equal("ERROR", vm.StateBadgeText);
            AssertNoDuplicateResults(vm);
            AssertVerdictIsUntouched(vm, hasVerdict);
        });
    }

    // The session does not know which kind of operation this was, because no step had started.
    [Fact]
    public void FailureBeforeTheScanStarts_IsShownAsAScanFailureAndKeepsTheVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            bool hasThrown = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.DuplicateState) && !hasThrown)
                {
                    hasThrown = true;
                    throw new InvalidOperationException("The view failed");
                }
            };

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.True(hasThrown);
            Assert.False(vm.IsOperationActive);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Error, "Duplicate scan failed: The view failed");
            AssertSafeVerdictIsShown(vm);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void LateReport_ChangesNothing(bool hasVerdict, bool isPaused)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await SetUpAsync(harness, hasVerdict);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);
            IProgress<VerificationProgress>? progress = await harness.DuplicateAudit.Entered.WaitAsync(_timeout);
            List<string?> changes = RecordChanges(vm);

            progress!.Report(Report("Late report", files: 1, totalFiles: 2, bytes: 1, totalBytes: 2, isPaused: isPaused));
            await Task.Yield();

            Assert.Empty(changes);
            AssertVerdictIsUntouched(vm, hasVerdict);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InputsChangedWhileScanning_SaysSoAndShowsNoResults(bool hasVerdict)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await SetUpAsync(harness, hasVerdict);
            AddDuplicateToBackup(harness);
            (Task scan, _) = await StartHeldScanAsync(harness);

            vm.Setup.AddDestination(harness.CreateDirectory("second_ssd"));
            Assert.Equal(RUNNING_HEADLINE, vm.OperationHeadline);
            harness.DuplicateAudit.Gate.Open();
            await scan.WaitAsync(_timeout);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Inputs changed during the duplicate scan.");
            AssertNoDuplicateResults(vm);
            harness.AssertVerdictCleared();
        });
    }

    // Every change is announced at once, so a listener can still cancel or change an input at this moment.
    [Theory]
    [InlineData("cancel")]
    [InlineData("change inputs")]
    public void InterruptionWhileResultsAreShown_LeavesNoDuplicates(string interruption)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            AddDuplicateToBackup(harness);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.HasDuplicates) || !vm.HasDuplicates)
                {
                    return;
                }

                if (interruption == "cancel")
                {
                    vm.ConfirmCancelCommand.Execute(null);
                }
                else
                {
                    vm.Setup.SelectedPreset = vm.Setup.FilterPresets[1];
                }
            };

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            AssertNoDuplicateResults(vm);
            if (interruption == "cancel")
            {
                VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, CANCELLED_NOTICE);
                AssertSafeVerdictIsShown(vm);
            }
            else
            {
                Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
                harness.AssertVerdictCleared();
            }
        });
    }

    // The window closes inside this notification, and the commands become available in it.
    [Theory]
    [InlineData("complete")]
    [InlineData("cancel")]
    [InlineData("fail")]
    public void EndOfScan_IsAnnouncedOnlyOnceEverythingElseIsUpToDate(string ending)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await VerifyAndFindADuplicateAsync(harness);
            MainViewModel vm = harness.ViewModel;
            harness.DuplicateAudit.Gate.Close();
            Task scan = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            vm.RequestCancelCommand.Execute(null);

            bool wasAnnounced = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.IsOperationActive))
                {
                    return;
                }

                wasAnnounced = true;
                Assert.False(vm.IsOperationActive);
                Assert.False(vm.IsCancelling);
                Assert.False(vm.CanPauseResume);
                Assert.False(vm.IsBatchIndeterminate);
                Assert.Equal("--:--", vm.EtaText);
                Assert.Equal(ending == "complete", vm.HasDuplicateScanResult);
                Assert.Equal(ending == "complete", vm.LastVerificationSummary?.DuplicateAnalysis is not null);
                Assert.Equal(ending != "cancel", vm.ShowCancelConfirmation);
                AssertSafeVerdictIsShown(vm);
            };

            switch (ending)
            {
                case "cancel":
                    vm.ConfirmCancelCommand.Execute(null);
                    break;
                case "fail":
                    harness.DuplicateAudit.Gate.FailureToThrow = new IOException("Drive went offline");
                    break;
            }

            harness.DuplicateAudit.Gate.Open();
            await scan.WaitAsync(_timeout);
            Assert.True(wasAnnounced);
            Assert.False(vm.ShowCancelConfirmation);
        });
    }

    private static MainViewModel SetUpBackedUpCard(VerdictTestHarness harness)
    {
        harness.WriteBackedUpPhoto(PHOTO);
        harness.ViewModel.Setup.SourcePath = harness.CardDir;
        harness.ViewModel.Setup.AddDestination(harness.BackupDir);
        return harness.ViewModel;
    }

    private static async Task<MainViewModel> SetUpAsync(VerdictTestHarness harness, bool hasVerdict)
    {
        if (!hasVerdict)
        {
            return SetUpBackedUpCard(harness);
        }

        await harness.VerifySafeCardAsync();
        return harness.ViewModel;
    }

    private static async Task VerifyAndFindADuplicateAsync(VerdictTestHarness harness)
    {
        await harness.VerifySafeCardAsync();
        AddDuplicateToBackup(harness);
        await harness.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        Assert.Equal(DuplicateState.HasGroups, harness.ViewModel.DuplicateState);
    }

    private static void AddDuplicateToBackup(VerdictTestHarness harness) => File.Copy(
        Path.Combine(harness.BackupDir, PHOTO),
        Path.Combine(harness.BackupDir, "IMG_0001_copy.JPG"));

    // The analyzer runs after the scans, so their reports were posted earlier and are already applied.
    private static async Task<(Task Scan, IProgress<VerificationProgress> Progress)> StartHeldScanAsync(
        VerdictTestHarness harness)
    {
        harness.DuplicateAudit.Gate.Close();
        Task scan = harness.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        IProgress<VerificationProgress>? progress = await harness.DuplicateAudit.Entered.WaitAsync(_timeout);
        return (scan, progress!);
    }

    private static List<string?> RecordChanges(MainViewModel vm)
    {
        List<string?> changes = new();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        return changes;
    }

    private static void AssertNoDuplicateResults(MainViewModel vm)
    {
        Assert.Equal(DuplicateState.NotScanned, vm.DuplicateState);
        Assert.Empty(vm.AllDuplicateGroups);
        Assert.Empty(vm.FilteredDuplicateGroups);
        Assert.Equal(0, vm.DuplicateFilesCount);
        Assert.Null(vm.LastVerificationSummary?.DuplicateAnalysis);
    }

    private static void AssertVerdictIsUntouched(MainViewModel vm, bool hasVerdict)
    {
        if (hasVerdict)
        {
            AssertSafeVerdictIsShown(vm);
        }
        else
        {
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
        }
    }

    private static void AssertSafeVerdictIsShown(MainViewModel vm)
    {
        VerdictTestHarness.AssertSafeIsShown(vm);
        Assert.True(vm.HasResults);
        Assert.NotNull(vm.LastVerificationSummary);
    }

    private static VerificationProgress Report(
        string phase,
        string currentFile = "",
        int files = 0,
        int totalFiles = 0,
        long bytes = 0,
        long totalBytes = 0,
        bool isPaused = false) => new(
        CurrentFile: currentFile,
        ProcessedFiles: files,
        TotalFiles: totalFiles,
        ProcessedBytes: bytes,
        TotalBytes: totalBytes,
        Phase: phase,
        IsPaused: isPaused);
}
