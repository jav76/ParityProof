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
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);
            SafetyVerdict verdict = vm.Verdict;
            string color = vm.BannerColor;
            Assert.Equal(SafetyVerdictKind.Unsafe, verdict.Kind);

            Notify(vm, OTHER_DRIVE, eventType);

            Assert.Equal(new Notice(NoticeSeverity.Info, message), vm.Notice);
            Assert.Equal(verdict, vm.Verdict);
            Assert.Equal(color, vm.BannerColor);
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

            Notify(vm, harness.CardDir, DriveEventType.Removed);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.Equal("Source drive was removed, so the last result no longer applies.", vm.Verdict.Explanation);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Drive removed: ");
        });
    }

    [Fact]
    public void RejectedBackup_ShowsAWarningAndKeepsTheVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;

            vm.AddDestination(harness.BackupDir);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Destination path has already been added.");
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void VerifyingWithoutABackup_OnlyShowsAWarning()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.SourcePath = harness.CardDir;

            await vm.VerifyCommand.ExecuteAsync(null);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Please add at least one backup destination.");
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.False(vm.IsOperationActive);
        });
    }

    [Fact]
    public void DriveEvent_DoesNotReplaceAWarning()
    {
        UiThreadSimulator.Run(() =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.AddDestination(harness.BackupDir);
            vm.AddDestination(harness.BackupDir);

            Notify(vm, OTHER_DRIVE, DriveEventType.Removed);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Destination path has already been added.");

            vm.DismissNoticeCommand.Execute(null);
            Assert.False(vm.HasNotice);

            Notify(vm, OTHER_DRIVE, DriveEventType.Removed);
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
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            harness.Copier.UnwritableDestination = harness.BackupDir;
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Notify(vm, harness.CardDir, DriveEventType.Removed);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Copy incomplete: ");
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void StartingAnOperation_ClearsTheLastNoticeButKeepsOneThatArrivesDuringIt()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            vm.AddDestination(harness.BackupDir);
            Assert.True(vm.HasNotice);
            harness.Engine.Gate.Close();

            Task run = vm.VerifyCommand.ExecuteAsync(null);
            Assert.False(vm.HasNotice);
            Notify(vm, OTHER_DRIVE, DriveEventType.Removed);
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
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            harness.Copier.Gate.Close();

            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            Notify(vm, OTHER_DRIVE, DriveEventType.Removed);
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
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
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

            Notify(vm, harness.CardDir, DriveEventType.Removed);
            vm.ConfirmCancelCommand.Execute(null);
            await run.WaitAsync(_timeout);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.StartsWith("Source drive was removed", vm.Verdict.Explanation);
        });
    }

    // While anything runs, the banner belongs to the operation, whatever the last verdict was.
    [Theory]
    [InlineData("verify")]
    [InlineData("duplicate-audit")]
    public void SafeColor_IsNotShownWhileAnOperationRuns(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            List<string> colorsWhileRunning = new();
            vm.PropertyChanged += (_, _) =>
            {
                if (vm.IsOperationActive)
                {
                    colorsWhileRunning.Add(vm.BannerColor);
                }
            };

            await (operation == "verify" ? vm.VerifyCommand : vm.ScanDuplicatesCommand).ExecuteAsync(null);

            Assert.NotEmpty(colorsWhileRunning);
            Assert.DoesNotContain(VerdictTestHarness.COLOR_SAFE, colorsWhileRunning);
            Assert.Equal(VerdictTestHarness.COLOR_SAFE, vm.BannerColor);
        });
    }

    [Fact]
    public void VerdictAndBannerColor_AreAnnouncedWhenTheyChange()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            SafetyVerdictKind announcedKind = vm.Verdict.Kind;
            string announcedColor = vm.BannerColor;
            vm.PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(MainViewModel.Verdict):
                        announcedKind = vm.Verdict.Kind;
                        break;
                    case nameof(MainViewModel.BannerColor):
                        announcedColor = vm.BannerColor;
                        break;
                }
            };

            await harness.VerifySafeCardAsync();
            Assert.Equal(SafetyVerdictKind.Safe, announcedKind);
            Assert.Equal(VerdictTestHarness.COLOR_SAFE, announcedColor);

            vm.SelectedPreset = vm.FilterPresets[1];
            Assert.Equal(SafetyVerdictKind.InputsChanged, announcedKind);
            Assert.Equal(vm.BannerColor, announcedColor);
            Assert.NotEqual(VerdictTestHarness.COLOR_SAFE, announcedColor);
        });
    }

    private static void Notify(MainViewModel vm, string drivePath, DriveEventType eventType) =>
        vm.ApplyDriveNotification(new DriveNotificationEventArgs(drivePath, "OTHER", isRemovable: true, eventType));
}
