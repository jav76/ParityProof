using System;
using System.IO;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelDuplicateStateTests
{
    [Fact]
    public void FreshStart_ReportsNotScanned()
    {
        UiThreadSimulator.Run(() =>
        {
            using VerdictTestHarness harness = new();

            AssertNotScanned(harness.ViewModel);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void VerifyWithoutDuplicateOption_ReportsNotScanned()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();

            AssertNotScanned(harness.ViewModel);
        });
    }

    [Theory]
    [InlineData("scan")]
    [InlineData("verify")]
    public void CompletedScanWithoutDuplicates_ReportsNoneFoundOnTheCheckedBackup(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);

            await RunDuplicateCheckAsync(vm, operation);

            Assert.Equal(DuplicateState.NoneFound, vm.DuplicateState);
            Assert.Equal("No duplicates found on 1 backup.", vm.DuplicateMessage);
        });
    }

    [Theory]
    [InlineData("scan")]
    [InlineData("verify")]
    public void CompletedScanWithDuplicates_ReportsHasGroups(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            AddDuplicateToBackup(harness);

            await RunDuplicateCheckAsync(vm, operation);

            Assert.Equal(DuplicateState.HasGroups, vm.DuplicateState);
            Assert.Single(vm.FilteredDuplicateGroups);
        });
    }

    [Theory]
    [InlineData("scan", "Duplicate scan not done.")]
    [InlineData("verify", "Check ended.")]
    public void SourceWithoutMedia_NeverReportsThatNoDuplicatesWereFound(string operation, string announcement)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.BackupDir, "IMG_0001.JPG");
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);

            await RunDuplicateCheckAsync(vm, operation);

            Assert.Equal(DuplicateState.NoSourceMedia, vm.DuplicateState);
            Assert.Equal(announcement, vm.Run.Announcement);
            Assert.Equal(
                "No media found on the card, so backups were not checked for duplicates.",
                vm.DuplicateMessage);
            Assert.DoesNotContain("0 duplicates", vm.Notice?.Message);
        });
    }

    [Theory]
    [InlineData("search")]
    [InlineData("group filter")]
    public void FilterHidingEveryGroup_SaysSoAndCanBeCleared(string filter)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            AddDuplicateToBackup(harness);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            if (filter == "search")
            {
                vm.SearchText = "no such file";
                vm.ApplyFilterCommand.Execute(null);
            }
            else
            {
                vm.DuplicateFilterMode = "RedundancyOnly";
            }

            Assert.Equal(DuplicateState.HiddenByFilter, vm.DuplicateState);
            Assert.Equal("No groups match this filter.", vm.DuplicateMessage);

            vm.ClearDuplicateFiltersCommand.Execute(null);

            Assert.Equal(DuplicateState.HasGroups, vm.DuplicateState);
            Assert.Single(vm.FilteredDuplicateGroups);
        });
    }

    [Theory]
    [InlineData("source")]
    [InlineData("destination")]
    [InlineData("mode")]
    [InlineData("preset")]
    public void ChangingInputs_AfterCleanScan_ReportsNotScanned(string input)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            switch (input)
            {
                case "source":
                    vm.Setup.SourcePath = harness.CreateDirectory("OTHER_CARD");
                    break;
                case "destination":
                    vm.Setup.AddDestination(harness.CreateDirectory("nas"));
                    break;
                case "mode":
                    vm.Setup.SelectedMode = vm.Setup.SelectedMode == VerificationMode.Full
                        ? VerificationMode.Quick
                        : VerificationMode.Full;
                    break;
                default:
                    vm.Setup.SelectedPreset = FilterPreset.AllCameraMediaWithSidecars;
                    break;
            }

            AssertNotScanned(vm);
            Assert.DoesNotContain("Duplicate scan complete", vm.Notice?.Message);
        });
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("fail")]
    public void CancelledOrFailedScan_AfterCompletedScan_ReportsNotScanned(string outcome)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            AddDuplicateToBackup(harness);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);
            Assert.Equal(DuplicateState.HasGroups, vm.DuplicateState);

            if (outcome == "cancel")
            {
                harness.DuplicateAudit.Gate.Close();
                Task run = vm.ScanDuplicatesCommand.ExecuteAsync(null);
                vm.ConfirmCancelCommand.Execute(null);
                await run;
            }
            else
            {
                harness.DuplicateAudit.Gate.FailureToThrow = new IOException("Backup destination went offline");
                await vm.ScanDuplicatesCommand.ExecuteAsync(null);
            }

            AssertNotScanned(vm);
            Assert.Empty(vm.AllDuplicateGroups);
            Assert.Equal(0, vm.DuplicateFilesCount);
            Assert.NotNull(vm.LastVerificationSummary);
            Assert.Null(vm.LastVerificationSummary.DuplicateAnalysis);
        });
    }

    [Fact]
    public void InputsChangedDuringScan_DiscardsTheResults()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            harness.DuplicateAudit.Gate.Close();
            Task run = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            await harness.DuplicateAudit.Entered;

            vm.Setup.AddDestination(harness.CreateDirectory("nas"));
            harness.DuplicateAudit.Gate.Open();
            await run;

            AssertNotScanned(vm);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Inputs changed during the duplicate scan");
        });
    }

    [Theory]
    [InlineData("scan")]
    [InlineData("verify")]
    public void DisconnectedBackup_IsNotCountedAsChecked(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            string unplugged = harness.CreateDirectory("nas");
            vm.Setup.AddDestination(unplugged);
            Directory.Delete(unplugged);

            await RunDuplicateCheckAsync(vm, operation);
            AssertNotScanned(vm);
            await vm.TurnOffForThisRunCommand.ExecuteAsync(null);

            Assert.Equal(DuplicateState.NoneFound, vm.DuplicateState);
            Assert.Equal("No duplicates found on 1 backup.", vm.DuplicateMessage);
            Assert.Contains("1 backup was not connected", vm.DuplicateMessageDetail);
        });
    }

    [Theory]
    [InlineData("scan")]
    [InlineData("verify")]
    public void EveryBackupDisconnected_ReportsNotScanned(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = SetUpBackedUpCard(harness);
            Directory.Delete(harness.BackupDir, recursive: true);

            await RunDuplicateCheckAsync(vm, operation);

            AssertNotScanned(vm);
            Assert.DoesNotContain("0 duplicates", vm.Notice?.Message);
            Assert.Null(vm.LastVerificationSummary?.DuplicateAnalysis);
        });
    }

    private static MainViewModel SetUpBackedUpCard(VerdictTestHarness harness)
    {
        MainViewModel vm = harness.ViewModel;
        harness.WriteBackedUpPhoto("IMG_0001.JPG");
        vm.Setup.SourcePath = harness.CardDir;
        vm.Setup.AddDestination(harness.BackupDir);
        return vm;
    }

    private static void AddDuplicateToBackup(VerdictTestHarness harness)
    {
        File.Copy(
            Path.Combine(harness.BackupDir, "IMG_0001.JPG"),
            Path.Combine(harness.BackupDir, "IMG_0001_copy.JPG"));
    }

    private static Task RunDuplicateCheckAsync(MainViewModel vm, string operation)
    {
        if (operation == "scan")
        {
            return vm.ScanDuplicatesCommand.ExecuteAsync(null);
        }

        vm.Setup.ScanDuplicatesDuringVerification = true;
        return vm.VerifyCommand.ExecuteAsync(null);
    }

    private static void AssertNotScanned(MainViewModel vm)
    {
        Assert.Equal(DuplicateState.NotScanned, vm.DuplicateState);
        Assert.Equal("Duplicates have not been checked yet.", vm.DuplicateMessage);
    }
}
