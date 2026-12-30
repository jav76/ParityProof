using System;
using System.IO;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelVerdictStateTests
{
    [Fact]
    public void ChangingSourcePath_AfterSafeVerdict_ClearsVerdictAndResults()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();

            harness.ViewModel.SourcePath = harness.CreateDirectory("CARD_B");

            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void VideoLeftOutByTheDefaultFilter_TurnsTheBannerYellowUntilItIsChecked()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("MVI_0002.MP4");

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.NotFullyChecked, vm.Verdict.Kind);
            Assert.Equal(VerdictTestHarness.COLOR_ATTENTION, vm.BannerColor);

            vm.SelectedPreset = FilterPreset.PhotosAndVideos;
            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal(VerdictTestHarness.COLOR_SAFE, vm.BannerColor);
        });
    }

    [Fact]
    public void ReassigningEquivalentSourcePath_AfterSafeVerdict_KeepsVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();

            harness.ViewModel.SourcePath = harness.CardDir + Path.DirectorySeparatorChar;

            Assert.True(harness.ViewModel.HasResults);
            Assert.Equal(SafetyVerdictKind.Safe, harness.ViewModel.Verdict.Kind);
        });
    }

    [Theory]
    [InlineData("preset")]
    [InlineData("mode")]
    [InlineData("disable-destination")]
    [InlineData("remove-destination")]
    [InlineData("add-destination")]
    [InlineData("destination-root-path")]
    public void ChangingVerificationInput_AfterSafeVerdict_ClearsVerdictAndResults(string input)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;

            switch (input)
            {
                case "preset":
                    vm.SelectedPreset = vm.FilterPresets[1];
                    break;
                case "mode":
                    vm.SelectedMode = VerificationMode.Deep;
                    break;
                case "disable-destination":
                    vm.Destinations[0].IsEnabled = false;
                    break;
                case "remove-destination":
                    vm.RemoveDestinationCommand.Execute(vm.Destinations[0]);
                    break;
                case "add-destination":
                    vm.AddDestination(harness.CreateDirectory("second_ssd"));
                    break;
                case "destination-root-path":
                    vm.Destinations[0].RootPath = harness.CreateDirectory("other_ssd");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(input), input, "Unknown verification input");
            }

            harness.AssertVerdictCleared();
        });
    }

    [Theory]
    [InlineData(VerificationMode.SuperFast)]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public void OnlyAnUnrelatedPhotoOfTheSameSizeOnTheBackup_IsUnsafeInEveryMode(VerificationMode mode)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.CardDir, "IMG_0001.JPG");
            harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");
            harness.WritePhoto(harness.BackupDir, "OLD_7777.JPG");
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            vm.SelectedMode = mode;

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(OverallSafetyStatus.UnsafeToFormat, vm.LastVerificationSummary?.SafetyStatus);
        });
    }

    // Two photos share a name and size, and the backup holds one of them outside its folder. Copying only a guess of the
    // missing one could leave the other with no backup under a safe verdict.
    [Theory]
    [InlineData("100CANON")]
    [InlineData("101CANON")]
    public void CopyAfterASuperFastCheck_BacksUpEveryPhotoWithARepeatedName(string backedUpFolder)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            foreach (string folder in new[] { "100CANON", "101CANON" })
            {
                byte[] content = new byte[4096];
                Random.Shared.NextBytes(content);
                Directory.CreateDirectory(Path.Combine(harness.CardDir, folder));
                File.WriteAllBytes(Path.Combine(harness.CardDir, folder, "IMG_0001.JPG"), content);
            }

            File.Copy(
                Path.Combine(harness.CardDir, backedUpFolder, "IMG_0001.JPG"),
                Path.Combine(harness.BackupDir, "IMG_0001.JPG"));
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            vm.SelectedMode = VerificationMode.SuperFast;
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(OverallSafetyStatus.UnsafeToFormat, vm.LastVerificationSummary?.SafetyStatus);

            await vm.CopyMissingCommand.ExecuteAsync(null);
            Assert.Equal(OverallSafetyStatus.SafeToFormat, vm.LastVerificationSummary?.SafetyStatus);

            vm.SelectedMode = VerificationMode.Full;
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(OverallSafetyStatus.SafeToFormat, vm.LastVerificationSummary?.SafetyStatus);
        });
    }

    [Fact]
    public void CardSwapAtSameMountPath_AfterSafeVerdict_ClearsVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;

            vm.ApplyDriveNotification(new DriveNotificationEventArgs(
                harness.CardDir,
                "EOS_DIGITAL",
                isRemovable: true,
                DriveEventType.Removed));

            File.Delete(Path.Combine(harness.CardDir, "IMG_0001.JPG"));
            harness.WritePhoto(harness.CardDir, "IMG_9001.JPG");

            vm.ApplyDriveNotification(new DriveNotificationEventArgs(
                harness.CardDir,
                "EOS_DIGITAL",
                isRemovable: true,
                DriveEventType.Inserted));

            Assert.Equal(harness.CardDir, vm.SourcePath);
            harness.AssertVerdictCleared();
        });
    }

    [Theory]
    [InlineData(DriveEventType.Removed)]
    [InlineData(DriveEventType.Inserted)]
    public void DriveEventForCardHoldingVerifiedSubfolder_ClearsVerdict(DriveEventType eventType)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            string dcimDir = Path.Combine(harness.CardDir, "DCIM");
            Directory.CreateDirectory(dcimDir);
            harness.WritePhoto(dcimDir, "IMG_0001.JPG");
            harness.WritePhoto(harness.BackupDir, "IMG_0001.JPG");
            vm.SourcePath = dcimDir;
            vm.AddDestination(harness.BackupDir);

            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);

            vm.ApplyDriveNotification(new DriveNotificationEventArgs(
                harness.CardDir,
                "EOS_DIGITAL",
                isRemovable: true,
                eventType));

            Assert.Equal(dcimDir, vm.SourcePath);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void RemovingSourceDrive_AfterReportExport_HidesThatCardsReport()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            vm.LastExportedReportPath = Path.Combine(harness.RootDir, "ParityProof_Audit.html");
            Assert.True(vm.HasExportedReport);

            vm.ApplyDriveNotification(new DriveNotificationEventArgs(
                harness.CardDir,
                "EOS_DIGITAL",
                isRemovable: true,
                DriveEventType.Removed));

            harness.AssertVerdictCleared();
            Assert.Null(vm.LastExportedReportPath);
        });
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("duplicate-audit")]
    public void StartingOperation_AfterSourceFolderVanished_ClearsVerdict(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            Directory.Delete(harness.CardDir, recursive: true);

            Task run = operation switch
            {
                "verify" => vm.VerifyCommand.ExecuteAsync(null),
                "duplicate-audit" => vm.ScanDuplicatesCommand.ExecuteAsync(null),
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation")
            };
            await run;

            harness.AssertVerdictCleared();
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Source directory not found");
        });
    }

    [Fact]
    public void ClearingDestinations_StopsTrackingTheClearedDestinations()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            BackupDestinationViewModel clearedDestination = vm.Destinations[0];

            vm.Destinations.Clear();
            harness.AssertVerdictCleared();

            string secondBackup = harness.CreateDirectory("second_ssd");
            harness.WritePhoto(secondBackup, "IMG_0001.JPG");
            vm.AddDestination(secondBackup);
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);

            clearedDestination.IsEnabled = false;

            Assert.True(vm.HasResults);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void RemovingUnrelatedDrive_KeepsVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();

            harness.ViewModel.ApplyDriveNotification(new DriveNotificationEventArgs(
                harness.CreateDirectory("OTHER_CARD"),
                "OTHER_CARD",
                isRemovable: true,
                DriveEventType.Removed));

            Assert.True(harness.ViewModel.HasResults);
            Assert.Equal(SafetyVerdictKind.Safe, harness.ViewModel.Verdict.Kind);
        });
    }

    [Fact]
    public void SourceDriveRemovedWhileVerifying_DiscardsTheInFlightVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);

            harness.Engine.Gate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(vm.IsOperationActive);

            vm.ApplyDriveNotification(new DriveNotificationEventArgs(
                harness.CardDir,
                "EOS_DIGITAL",
                isRemovable: true,
                DriveEventType.Removed));
            harness.Engine.Gate.Open();
            await run;

            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void CancelledVerifyOfNewCard_LeavesNoPreviousResults()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            string cardB = harness.CreateDirectory("CARD_B");
            harness.WritePhoto(cardB, "IMG_9001.JPG");
            vm.SourcePath = cardB;

            harness.Engine.Gate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);
            vm.ConfirmCancelCommand.Execute(null);
            await run;

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Verification cancelled by user.");
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void DuplicateAudit_AfterUnsafeVerdict_DoesNotPaintBannerGreen()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);

            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            string unsafeColor = vm.BannerColor;

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.NotEqual(VerdictTestHarness.COLOR_SAFE, vm.BannerColor);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            Assert.Equal(unsafeColor, vm.BannerColor);
            Assert.True(vm.HasResults);
        });
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("fail")]
    public void DuplicateAudit_CancelledOrFailedAfterSafeVerdict_KeepsShowingTheVerdict(string outcome)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;

            if (outcome == "cancel")
            {
                harness.DuplicateAudit.Gate.Close();
                Task run = vm.ScanDuplicatesCommand.ExecuteAsync(null);
                vm.ConfirmCancelCommand.Execute(null);
                await run;

                VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Duplicate scan cancelled by user.");
            }
            else
            {
                harness.DuplicateAudit.Gate.FailureToThrow = new IOException("Backup destination went offline");
                await vm.ScanDuplicatesCommand.ExecuteAsync(null);

                VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Error, "Duplicate scan failed: ");
            }

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal(VerdictTestHarness.COLOR_SAFE, vm.BannerColor);
            Assert.True(vm.HasResults);
            Assert.NotNull(vm.LastVerificationSummary);
            Assert.True(vm.ExportReportCommand.CanExecute("html"));
        });
    }

    [Fact]
    public void DuplicateAudit_WithoutVerification_DoesNotPaintBannerGreen()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.NotEqual(VerdictTestHarness.COLOR_SAFE, vm.BannerColor);
            Assert.NotEqual(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.False(vm.ExportReportCommand.CanExecute("html"));
        });
    }
}
