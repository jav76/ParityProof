using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Notices tell the user something without touching the verdict, unless the event behind them invalidates it.
/// </summary>
public sealed class MainViewModelNoticeTests
{
    private const string OTHER_DRIVE = "/media/other-drive";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(DriveEventType.Inserted, "Removable media detected: OTHER (/media/other-drive)")]
    [InlineData(DriveEventType.Removed, "Drive removed: /media/other-drive")]
    public void UnrelatedDriveEvent_LeavesAnUnsafeVerdictAndItsExplanation(DriveEventType eventType, string message)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.CardDir, "IMG_0001.JPG");
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);
            SafetyVerdict verdict = vm.Verdict;
            Assert.Equal(SafetyVerdictKind.Unsafe, verdict.Kind);

            harness.ChangeDrive(OTHER_DRIVE, eventType);

            Assert.Equal(new Notice(NoticeSeverity.Info, message), vm.Notice);
            Assert.Equal(verdict, vm.Verdict);
            Assert.False(vm.IsOperationActive);
        });
    }

    [Fact]
    public void RemovingTheCard_ShowsANoticeAndSaysWhyTheVerdictIsGone()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;

            harness.ChangeDrive(harness.CardDir, DriveEventType.Removed);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.Equal("Source drive was removed, so the last result no longer applies.", vm.Verdict.Explanation);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Drive removed: ");
        });
    }

    [Fact]
    public void RejectedBackup_ShowsAProblemAndKeepsTheVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;

            vm.Setup.AddDestination(harness.BackupDir);

            Assert.Equal("This folder is already one of your backups.", vm.Setup.BackupsProblem);
            Assert.False(vm.HasNotice);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void VerifyingWithoutABackup_OnlyShowsAProblem()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal("Add at least one backup first.", vm.Setup.BackupsProblem);
            Assert.False(vm.HasNotice);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.False(vm.IsOperationActive);
        });
    }

    [Fact]
    public void FailedVerification_IsNotReplacedByADriveEvent()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.CardDir, "IMG_0001.JPG");
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            harness.Engine.Gate.FailureToThrow = new IOException("Drive went offline");
            await vm.VerifyCommand.ExecuteAsync(null);

            harness.ChangeDrive(OTHER_DRIVE, DriveEventType.Removed);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Error, "Verification failed: Drive went offline");
        });
    }

    [Fact]
    public void DriveEvent_ReplacesAnEarlierOne()
    {
        using VerdictTestHarness harness = new();
        MainViewModel vm = harness.ViewModel;

        harness.ChangeDrive(OTHER_DRIVE, DriveEventType.Removed);
        harness.ChangeDrive("/media/third-drive", DriveEventType.Removed);

        VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Drive removed: /media/third-drive");
    }

    [Fact]
    public void MissingCardProblem_GoesAwayWhenTheCardIsInserted()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = string.Empty;
            vm.Setup.AddDestination(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal("Choose the card or its folder first.", vm.Setup.CardProblem);

            harness.ChangeDrive(harness.CardDir, DriveEventType.Inserted);

            Assert.Equal(harness.CardDir, vm.Setup.SourcePath);
            Assert.Null(vm.Setup.CardProblem);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Removable media detected: ");
        });
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("duplicate-audit")]
    public void MissingBackupProblem_GoesAwayWhenABackupIsAdded(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;
            await (operation == "verify" ? vm.VerifyCommand : vm.ScanDuplicatesCommand).ExecuteAsync(null);
            Assert.Equal("Add at least one backup first.", vm.Setup.BackupsProblem);

            vm.Setup.AddDestination(harness.BackupDir);

            Assert.Null(vm.Setup.BackupsProblem);
            Assert.False(vm.HasNotice);
        });
    }

    [Fact]
    public void DriveNotice_StaysWhenAnInputChangesDuringARun()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.DuplicateAudit.Gate.Close();
            Task run = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            harness.ChangeDrive(OTHER_DRIVE, DriveEventType.Removed);

            vm.Setup.SelectedPreset = vm.Setup.FilterPresets[1];

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Drive removed: ");
            harness.DuplicateAudit.Gate.Open();
            await run.WaitAsync(_timeout);
        });
    }

    // Each of these is announced while a verification starts. A change made in response must not become part of what
    // the verification believes it checked.
    [Theory]
    [InlineData(nameof(MainViewModel.Verdict))]
    [InlineData(nameof(MainViewModel.IsOperationActive))]
    [InlineData(nameof(MainViewModel.HasResults))]
    [InlineData(nameof(MainViewModel.DuplicateState))]
    public void BackupAddedWhileAVerificationStarts_IsNotReportedAsChecked(string announcedProperty)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);
            string secondBackup = harness.CreateDirectory("nas");
            bool hasAdded = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == announcedProperty && vm.LastVerificationSummary is null && !hasAdded)
                {
                    hasAdded = true;
                    vm.Setup.AddDestination(secondBackup);
                }
            };

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.True(hasAdded);
            Assert.NotEqual(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Inputs changed during verification.");
        });
    }

    [Fact]
    public void DriveEvent_DoesNotReplaceAWarning()
    {
        UiThreadSimulator.Run(() =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.AddDestination(harness.BackupDir);
            vm.Setup.AddDestination(harness.BackupDir);
            vm.Notice = new Notice(NoticeSeverity.Warning, "Copy incomplete.");

            harness.ChangeDrive(OTHER_DRIVE, DriveEventType.Removed);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Copy incomplete.");
            Assert.Equal("This folder is already one of your backups.", vm.Setup.BackupsProblem);

            vm.DismissNoticeCommand.Execute(null);
            Assert.False(vm.HasNotice);

            harness.ChangeDrive(OTHER_DRIVE, DriveEventType.Removed);
            Assert.True(vm.HasNotice);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void CopyFailure_StaysVisibleWhenTheCardIsRemoved()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            harness.Copier.UnwritableDestination = harness.BackupDir;
            await vm.CopyMissingCommand.ExecuteAsync(null);

            harness.ChangeDrive(harness.CardDir, DriveEventType.Removed);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Copy incomplete: ");
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void StartingAnOperation_ClearsTheLastNoticeAndProblemButKeepsANoticeThatArrivesDuringIt()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.AddDestination(harness.BackupDir);
            Assert.NotNull(vm.Setup.BackupsProblem);
            vm.Notice = new Notice(NoticeSeverity.Warning, "Copy incomplete.");
            harness.Engine.Gate.Close();

            Task run = vm.VerifyCommand.ExecuteAsync(null);
            Assert.False(vm.HasNotice);
            Assert.Null(vm.Setup.BackupsProblem);
            harness.ChangeDrive(OTHER_DRIVE, DriveEventType.Removed);
            Assert.Equal("Verification in progress", vm.OperationHeadline);
            harness.Engine.Gate.Open();
            await run.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Drive removed: ");
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void NoticeDuringACopy_IsStillThereWhenItsVerificationStarts()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            harness.Copier.Gate.Close();

            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            harness.ChangeDrive(OTHER_DRIVE, DriveEventType.Removed);
            harness.Copier.Gate.Open();
            await copy.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Drive removed: ");
        });
    }

    // The verdict from before the copy no longer describes the backups, so a scan must not bring it back.
    [Fact]
    public void DuplicateScanAfterAStoppedCopy_DoesNotBringBackTheOldVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            harness.Copier.Gate.FailureToThrow = new IOException("Drive went offline");
            await vm.CopyMissingCommand.ExecuteAsync(null);

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.Equal(
                "A backup copy started after the last verification, so the last result no longer applies.",
                vm.Verdict.Explanation);
            Assert.True(vm.CanStartCopy);
        });
    }

    [Fact]
    public void CardRemovedDuringACancelledVerification_IsNamedAsTheReason()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.Engine.Gate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);

            harness.ChangeDrive(harness.CardDir, DriveEventType.Removed);
            vm.ConfirmCancelCommand.Execute(null);
            await run.WaitAsync(_timeout);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.StartsWith("Source drive was removed", vm.Verdict.Explanation);
        });
    }

    // The window hides the verdict exactly while an operation is active, so it must stay active for the whole run.
    // VerdictViewTests checks the window itself.
    [Theory]
    [InlineData("verify")]
    [InlineData("duplicate-audit")]
    public void SafeVerdict_IsNotShownWhileAnOperationRuns(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            List<bool> activeChanges = new();
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.IsOperationActive))
                {
                    activeChanges.Add(vm.IsOperationActive);
                }
            };

            await (operation == "verify" ? vm.VerifyCommand : vm.ScanDuplicatesCommand).ExecuteAsync(null);

            Assert.Equal([true, false], activeChanges);
            VerdictTestHarness.AssertSafeIsShown(vm);
        });
    }

    [Fact]
    public void VerdictAndOperationState_AreAnnouncedWhenTheyChange()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            SafetyVerdictKind announcedKind = vm.Verdict.Kind;
            bool isActiveAnnounced = vm.IsOperationActive;
            bool isCancellingAnnounced = vm.IsCancelling;
            vm.PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(MainViewModel.Verdict):
                        announcedKind = vm.Verdict.Kind;
                        break;
                    case nameof(MainViewModel.IsOperationActive):
                        isActiveAnnounced = vm.IsOperationActive;
                        break;
                    case nameof(MainViewModel.IsCancelling):
                        isCancellingAnnounced = vm.IsCancelling;
                        break;
                }
            };

            await harness.VerifySafeCardAsync();
            Assert.Equal(SafetyVerdictKind.Safe, announcedKind);
            Assert.False(isActiveAnnounced);

            vm.Setup.SelectedPreset = vm.Setup.FilterPresets[1];
            Assert.Equal(SafetyVerdictKind.InputsChanged, announcedKind);
            Assert.False(isActiveAnnounced);

            harness.Engine.Gate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(isActiveAnnounced);
            Assert.False(isCancellingAnnounced);
            vm.ConfirmCancelCommand.Execute(null);
            Assert.True(isActiveAnnounced);
            Assert.True(isCancellingAnnounced);
            await run.WaitAsync(_timeout);
            Assert.False(isActiveAnnounced);
            Assert.False(isCancellingAnnounced);
            Assert.Equal(SafetyVerdictKind.NotChecked, announcedKind);
        });
    }

    [Fact]
    public void PausedOperation_IsAnnounced()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            bool isPausedAnnounced = false;
            string? announcedHeadline = null;
            vm.PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(MainViewModel.IsPaused):
                        isPausedAnnounced = vm.IsPaused;
                        break;
                    case nameof(MainViewModel.OperationHeadline):
                        announcedHeadline = vm.OperationHeadline;
                        break;
                }
            };

            Task run = await OperationPauser.StartAndPauseAsync(
                vm,
                "Verification paused",
                () => Task.CompletedTask,
                () => vm.VerifyCommand.ExecuteAsync(null));

            Assert.True(isPausedAnnounced);
            Assert.Equal("Verification paused", announcedHeadline);
            vm.ConfirmCancelCommand.Execute(null);
            await run.WaitAsync(_timeout);
        });
    }
}
