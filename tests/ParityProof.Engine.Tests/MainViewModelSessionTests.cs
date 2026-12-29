using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelSessionTests
{
    private const string CANCELLED_BADGE = "VERIFICATION CANCELLED";
    private const string FAILED_BADGE = "VERIFICATION FAILED";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateReport_CannotReplaceAFinishedVerdict(bool isPaused)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            IProgress<VerificationProgress> progress = await harness.Engine.Finishing.WaitAsync(_timeout);
            List<string?> changes = RecordChanges(harness.ViewModel);

            progress.Report(LateReport(isPaused));
            await Task.Yield();

            Assert.Empty(changes);
            Assert.StartsWith(VerdictTestHarness.SAFE_BADGE_PREFIX, harness.ViewModel.SafetyBadgeText);
            Assert.Equal(VerdictTestHarness.COLOR_SAFE, harness.ViewModel.SafetyBadgeColor);
        });
    }

    [Fact]
    public void CancelConfirmedAsTheEngineFinishes_ShowsNoVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            harness.Engine.FinishGate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);
            await harness.Engine.Finishing.WaitAsync(_timeout);

            vm.RequestCancelCommand.Execute(null);
            vm.ConfirmCancelCommand.Execute(null);
            Assert.True(vm.IsCancelling);
            Assert.False(vm.ShowCancelConfirmation);
            harness.Engine.FinishGate.Open();
            await run.WaitAsync(_timeout);

            Assert.Equal(CANCELLED_BADGE, vm.SafetyBadgeText);
            Assert.Equal("Verification cancelled by user.", vm.StatusMessage);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void CancellationNobodyAskedFor_ShowsAFailure()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            harness.Engine.Gate.FailureToThrow = new OperationCanceledException("The drive did not answer");

            await harness.ViewModel.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(FAILED_BADGE, harness.ViewModel.SafetyBadgeText);
            Assert.Equal("ERROR", harness.ViewModel.StateBadgeText);
            Assert.Equal("Error: The drive did not answer", harness.ViewModel.StatusMessage);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void InputsChangedWhileVerifying_SaysSoInsteadOfShowingAVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.Engine.Gate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);

            vm.AddDestination(harness.CreateDirectory("second_ssd"));
            Assert.Equal("VERIFICATION IN PROGRESS", vm.SafetyBadgeText);
            harness.Engine.Gate.Open();
            await run.WaitAsync(_timeout);

            Assert.Equal(VerdictTestHarness.INPUTS_CHANGED_BADGE, vm.SafetyBadgeText);
            Assert.StartsWith("Inputs changed during verification.", vm.StatusMessage);
            harness.AssertVerdictCleared();
        });
    }

    // Every change is announced at once, so a listener can still interrupt the run after its verdict was applied.
    [Theory]
    [InlineData("cancel", CANCELLED_BADGE)]
    [InlineData("fail", FAILED_BADGE)]
    [InlineData("change inputs", VerdictTestHarness.INPUTS_CHANGED_BADGE)]
    public void InterruptionWhileTheVerdictIsApplied_TakesItBack(string interruption, string expectedBadge)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            bool wasInterrupted = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.VerifiedCount) || vm.VerifiedCount == 0)
                {
                    return;
                }

                wasInterrupted = true;
                Assert.NotNull(vm.LastVerificationSummary);
                switch (interruption)
                {
                    case "cancel":
                        vm.ConfirmCancelCommand.Execute(null);
                        break;
                    case "fail":
                        throw new InvalidOperationException("The view failed");
                    default:
                        vm.SelectedPreset = vm.FilterPresets[1];
                        break;
                }
            };

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.True(wasInterrupted);
            Assert.False(vm.IsOperationActive);
            Assert.Equal(expectedBadge, vm.SafetyBadgeText);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void VerificationAfterADuplicateScan_ShowsItsOwnTexts()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);
            Assert.Equal("DUPLICATE AUDIT COMPLETE", vm.SafetyBadgeText);
            harness.Engine.Gate.Close();
            harness.Engine.FinishGate.Close();

            Task run = vm.VerifyCommand.ExecuteAsync(null);

            Assert.True(vm.IsOperationActive);
            Assert.Equal("MEDIA VERIFICATION", vm.OperationTitle);
            Assert.Equal("#38BDF8", vm.OperationAccentColor);
            Assert.Equal("VERIFICATION IN PROGRESS", vm.SafetyBadgeText);
            Assert.Equal("Scanning source and destination directories...", vm.StatusMessage);
            Assert.Equal("Scanning Source Directory...", vm.CurrentProgressPhase);
            Assert.Equal("Traversing file tree...", vm.CurrentFileDetailText);
            Assert.Equal("Scanning directory...", vm.BatchProgressSummaryText);
            Assert.Equal("0 found", vm.FilesCounterText);
            Assert.Equal("0.0 MB/s", vm.ThroughputText);

            harness.Engine.Gate.Open();
            IProgress<VerificationProgress> progress = await harness.Engine.Finishing.WaitAsync(_timeout);
            progress.Report(new VerificationProgress(
                CurrentFile: "DCIM/100CANON",
                ProcessedFiles: 0,
                TotalFiles: 0,
                ProcessedBytes: 0,
                TotalBytes: 0,
                Phase: "Indexing"));
            await Task.Yield();
            Assert.Equal("Traversing: DCIM/100CANON", vm.CurrentFileDetailText);

            vm.ConfirmCancelCommand.Execute(null);
            harness.Engine.FinishGate.Open();
            await run.WaitAsync(_timeout);

            Assert.Equal(CANCELLED_BADGE, vm.SafetyBadgeText);
            Assert.Equal("Verification cancelled by user.", vm.StatusMessage);
            harness.AssertVerdictCleared();
        });
    }

    // Commands are called directly, as a caller that skips CanExecute would.
    [Theory]
    [InlineData("verify", "verify")]
    [InlineData("verify", "duplicate-audit")]
    [InlineData("verify", "copy")]
    [InlineData("duplicate-audit", "verify")]
    [InlineData("copy", "verify")]
    [InlineData("copy", "duplicate-audit")]
    public void SecondOperation_IsRefusedAndChangesNothing(string active, string requested)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            Assert.True(vm.CanStartCopy);
            int verificationCount = harness.Engine.RunCount;

            OperationGate gate = active switch
            {
                "verify" => harness.Engine.Gate,
                "duplicate-audit" => harness.DuplicateAudit.Gate,
                _ => harness.Copier.Gate
            };
            gate.Close();
            Task run = StartAsync(vm, active);
            Assert.True(vm.IsOperationActive);
            List<string?> changes = RecordChanges(vm);

            Task refused = StartAsync(vm, requested);

            Assert.True(refused.IsCompletedSuccessfully);
            Assert.Empty(changes);

            gate.Open();
            await run.WaitAsync(_timeout);

            Assert.False(vm.IsOperationActive);
            Assert.Equal(verificationCount + (active == "duplicate-audit" ? 0 : 1), harness.Engine.RunCount);
        });
    }

    // The window closes inside this notification, and the commands become available in it.
    [Theory]
    [InlineData("complete", VerdictTestHarness.SAFE_BADGE_PREFIX)]
    [InlineData("cancel", CANCELLED_BADGE)]
    [InlineData("fail", FAILED_BADGE)]
    public void EndOfVerification_IsAnnouncedOnlyOnceEverythingElseIsUpToDate(string ending, string expectedBadge)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.Engine.Gate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);

            bool wasAnnounced = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.IsOperationActive))
                {
                    return;
                }

                wasAnnounced = true;
                Assert.False(vm.IsOperationActive);
                Assert.False(vm.IsRunning);
                Assert.False(vm.IsCancelling);
                Assert.False(vm.CanPauseResume);
                Assert.False(vm.IsBatchIndeterminate);
                Assert.Equal("--:--", vm.EtaText);
                Assert.StartsWith(expectedBadge, vm.SafetyBadgeText);
                Assert.Equal(ending == "complete", vm.HasResults);
                Assert.True(vm.ScanDuplicatesCommand.CanExecute(null));
            };

            switch (ending)
            {
                case "cancel":
                    vm.ConfirmCancelCommand.Execute(null);
                    break;
                case "fail":
                    harness.Engine.Gate.FailureToThrow = new IOException("Drive went offline");
                    break;
            }

            harness.Engine.Gate.Open();
            await run.WaitAsync(_timeout);
            Assert.True(wasAnnounced);
        });
    }

    private static MainViewModel SetUpBackedUpCard(VerdictTestHarness harness)
    {
        harness.WriteBackedUpPhoto("IMG_0001.JPG");
        harness.ViewModel.SourcePath = harness.CardDir;
        harness.ViewModel.AddDestination(harness.BackupDir);
        return harness.ViewModel;
    }

    private static Task StartAsync(MainViewModel vm, string operation) => operation switch
    {
        "verify" => vm.VerifyCommand.ExecuteAsync(null),
        "duplicate-audit" => vm.ScanDuplicatesCommand.ExecuteAsync(null),
        "copy" => vm.CopyMissingCommand.ExecuteAsync(null),
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation")
    };

    private static List<string?> RecordChanges(MainViewModel vm)
    {
        List<string?> changes = new();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        return changes;
    }

    private static VerificationProgress LateReport(bool isPaused) => new(
        CurrentFile: "IMG_0001.JPG",
        ProcessedFiles: 1,
        TotalFiles: 2,
        ProcessedBytes: 1,
        TotalBytes: 2,
        Phase: "Late report",
        IsPaused: isPaused);
}
