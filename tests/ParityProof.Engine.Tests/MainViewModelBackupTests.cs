using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.App.Preferences;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// The card has one photo, which is on both backups: "ssd" and "nas".
/// </summary>
public sealed class MainViewModelBackupTests
{
    private const string BOTH_CHECKED = "The only file has a good copy on every backup. Checked 2 backups: ssd and nas.";
    private const string FIRST_ID = "8202-B53A";
    private const string SECOND_ID = "A6F4-C517";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void ADisconnectedBackup_StopsTheCheckAndIsNamedInTheVerdictWhenItIsLeftOut()
    {
        Run(async (harness, vm, nas) =>
        {
            Directory.Delete(nas, recursive: true);

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(0, harness.Engine.RunCount);
            Assert.False(vm.HasResults);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.Equal("--:--", vm.DurationFormatted);
            Assert.Equal("nas is not connected.", vm.BackupQuestion?.Message);
            Assert.Equal(
                "Connect it to continue. You can also turn it off for this run. The result will say so.",
                vm.BackupQuestion?.Detail);

            await vm.TurnOffForThisRunCommand.ExecuteAsync(null);

            Assert.False(vm.HasBackupQuestion);
            Assert.Equal(SafetyVerdictKind.NotFullyChecked, vm.Verdict.Kind);
            Assert.Equal("Not every backup was checked", vm.Verdict.Headline);
            Assert.Contains("Checked 1 of 2 backups: ssd. nas was not connected.", vm.Verdict.Explanation);
            Assert.Equal(["ssd"], vm.CheckedBackups.Select(backup => backup.Name));
            Assert.True(vm.Destinations[1].IsEnabled);

            // Only for that run.
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(vm.HasBackupQuestion);
            Assert.Equal(1, harness.Engine.RunCount);
        });
    }

    // The start of a check clears the messages of the last run, and a drive could answer before that. On a computer with
    // one processor that happens each time, elsewhere it is rare, which is why there are so many runs.
    [Fact]
    public void TheQuestion_IsShownHoweverFastTheDriveAnswers()
    {
        Run(async (_, vm, nas) =>
        {
            Directory.Delete(nas, recursive: true);
            for (int run = 1; run <= 500; run++)
            {
                await vm.VerifyCommand.ExecuteAsync(null);
                Assert.True(vm.HasBackupQuestion, $"No question in run {run}");
            }
        });
    }

    [Fact]
    public void ACancelledQuestion_LeavesNothingRunningAndNoVerdict()
    {
        Run(async (harness, vm, nas) =>
        {
            Directory.Delete(nas, recursive: true);
            await vm.VerifyCommand.ExecuteAsync(null);

            vm.DismissBackupQuestionCommand.Execute(null);
            await vm.RetryWithBackupsCommand.ExecuteAsync(null);
            await vm.TurnOffForThisRunCommand.ExecuteAsync(null);

            Assert.False(vm.HasBackupQuestion);
            Assert.False(vm.IsOperationActive);
            Assert.Equal(0, harness.Engine.RunCount);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
        });
    }

    [Theory]
    [InlineData("drive event")]
    [InlineData("try again")]
    [InlineData("window activated")]
    public void ConnectingTheBackup_StartsTheCheckWithBoth(string cause)
    {
        Run(async (harness, vm, nas) =>
        {
            Directory.Move(nas, nas + " unplugged");
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal("Not connected", vm.Destinations[1].UnavailableText);
            Directory.Move(nas + " unplugged", nas);

            switch (cause)
            {
                case "drive event":
                    harness.ChangeDrive(nas, DriveEventType.Inserted);
                    break;
                case "try again":
                    await vm.RetryWithBackupsCommand.ExecuteAsync(null);
                    break;
                default:
                    vm.RefreshBackups();
                    break;
            }

            await WaitForResultsAsync(vm);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal(BOTH_CHECKED, vm.Verdict.Explanation);
            Assert.Null(vm.Destinations[1].UnavailableText);
            Assert.False(vm.HasBackupQuestion);
        });
    }

    [Fact]
    public void ABackupThatWasTurnedOffBefore_IsNotAskedAboutButNamed()
    {
        Run(async (_, vm, nas) =>
        {
            Directory.Delete(nas, recursive: true);
            vm.Destinations[1].IsEnabled = false;

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.False(vm.HasBackupQuestion);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.EndsWith("Checked 1 of 2 backups: ssd. nas was turned off.", vm.Verdict.Explanation);
        });
    }

    [Theory]
    [InlineData(DriveEventType.Removed, "nas was disconnected, so the last result no longer applies.")]
    [InlineData(DriveEventType.Inserted, "nas was connected again, so the last result no longer applies.")]
    public void ADriveEventForACheckedBackup_RetiresTheVerdict(DriveEventType eventType, string explanation)
    {
        Run(async (harness, vm, nas) =>
        {
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(BOTH_CHECKED, vm.Verdict.Explanation);

            harness.ChangeDrive(nas, eventType);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.Equal(explanation, vm.Verdict.Explanation);
            harness.AssertVerdictCleared();
        });
    }

    // No drive event comes for a deleted folder or for a share.
    [Fact]
    public void ACheckedBackupThatIsFoundMissing_RetiresTheVerdict()
    {
        Run(async (harness, vm, nas) =>
        {
            await vm.VerifyCommand.ExecuteAsync(null);
            await BackupReadings.WaitAsync(vm);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Directory.Delete(nas, recursive: true);

            vm.RefreshBackups();
            await BackupReadings.WaitAsync(vm);

            Assert.Equal("nas was disconnected, so the last result no longer applies.", vm.Verdict.Explanation);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void ABackupThatWasNotChecked_KeepsTheVerdictWhenItComesBack()
    {
        Run(async (harness, vm, nas) =>
        {
            Directory.Delete(nas, recursive: true);
            await vm.VerifyCommand.ExecuteAsync(null);
            await vm.TurnOffForThisRunCommand.ExecuteAsync(null);
            Directory.CreateDirectory(nas);

            harness.ChangeDrive(nas, DriveEventType.Inserted);
            await BackupReadings.WaitAsync(vm);

            Assert.Equal(BackupAvailability.Connected, vm.Destinations[1].Availability);
            Assert.Equal(SafetyVerdictKind.NotFullyChecked, vm.Verdict.Kind);
            Assert.True(vm.HasResults);
        });
    }

    [Fact]
    public void ABackupUnpluggedDuringTheCheck_DiscardsTheResults()
    {
        Run(async (harness, vm, nas) =>
        {
            harness.Engine.FinishGate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);
            await harness.Engine.Finishing.WaitAsync(_timeout);

            harness.ChangeDrive(nas, DriveEventType.Removed);
            harness.Engine.FinishGate.Open();
            await run.WaitAsync(_timeout);

            harness.AssertVerdictCleared();
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Inputs changed during verification.");
        });
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("duplicates")]
    public void ADifferentDriveAtThePathOfABackup_IsNotUsedWithoutAsking(string operation)
    {
        Run(async (harness, vm, nas) =>
        {
            vm.Destinations[1].VolumeId = FIRST_ID;
            harness.Volumes.Ids["nas"] = SECOND_ID;

            await StartAsync(vm, operation);

            AssertNothingRan(harness);
            Assert.Equal("nas is on a different drive than before.", vm.BackupQuestion?.Message);
            Assert.Equal(
                $"Connect the right drive to continue, or use this one if {nas} is the right folder. " +
                "You can also turn it off for this run. The result will say so.",
                vm.BackupQuestion?.Detail);
            Assert.Equal("Different drive", vm.Destinations[1].UnavailableText);
            Assert.False(vm.Destinations[1].HasSpaceInfo);

            await vm.UseDifferentDriveCommand.ExecuteAsync(null);

            Assert.False(vm.HasBackupQuestion);
            Assert.Equal(SECOND_ID, vm.Destinations[1].VolumeId);
            Assert.True(vm.Destinations[1].HasSpaceInfo);
            Assert.Equal(operation == "verify", vm.Verdict.Kind == SafetyVerdictKind.Safe);
            Assert.Equal(operation == "duplicates", vm.HasDuplicateScanResult);
        });
    }

    // When a network share is not mounted, its empty folder is still there, on the drive of the computer. A copy would
    // go to that drive and then pass as a backup.
    [Theory]
    [InlineData(null, FIRST_ID)]
    [InlineData(FIRST_ID, null)]
    public void AFolderThatIsNotOnTheShareAnymore_IsAskedAbout(string? earlierId, string? id)
    {
        Run(async (harness, vm, _) =>
        {
            SetId(earlierId);
            vm.Destinations[1].VolumeId = null;
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            SetId(id);

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.True(vm.BackupQuestion?.IsAboutADifferentDrive);
            Assert.NotEqual(SafetyVerdictKind.Safe, vm.Verdict.Kind);

            void SetId(string? value)
            {
                harness.Volumes.Ids.Clear();
                if (value is not null)
                {
                    harness.Volumes.Ids["nas"] = value;
                }
            }
        });
    }

    [Fact]
    public void ADriveWithoutAnId_IsUsedAndTheTooltipSaysSo()
    {
        Run(async (harness, vm, nas) =>
        {
            harness.Volumes.Ids["ssd"] = FIRST_ID;
            vm.Destinations[0].VolumeId = null;

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal(harness.BackupDir, vm.Destinations[0].PathDescription);
            Assert.StartsWith($"{nas}\nThis drive has no ID", vm.Destinations[1].PathDescription);
        });
    }

    [Fact]
    public void AcceptingTheDriveOnTheCard_ContinuesTheCheck()
    {
        Run(async (harness, vm, _) =>
        {
            harness.Volumes.Ids["nas"] = SECOND_ID;
            vm.Destinations[1].VolumeId = FIRST_ID;
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(vm.HasBackupQuestion);

            vm.Destinations[1].UseThisDriveCommand.Execute(null);
            await WaitForResultsAsync(vm);

            Assert.Equal(BOTH_CHECKED, vm.Verdict.Explanation);
        });
    }

    [Fact]
    public void ACopyWithoutADisconnectedBackup_IsAskedAboutAndSaysSoInTheVerdict()
    {
        Run(async (harness, vm, nas) =>
        {
            harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");
            Directory.Delete(nas, recursive: true);
            await vm.VerifyCommand.ExecuteAsync(null);
            await vm.TurnOffForThisRunCommand.ExecuteAsync(null);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.False(harness.Copier.Entered.IsCompleted);
            Assert.Equal("nas is not connected.", vm.BackupQuestion?.Message);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);

            await vm.TurnOffForThisRunCommand.ExecuteAsync(null);

            Assert.True(File.Exists(Path.Combine(harness.BackupDir, "IMG_0002.JPG")));
            Assert.False(Directory.Exists(nas));
            Assert.Equal(SafetyVerdictKind.NotFullyChecked, vm.Verdict.Kind);
            Assert.Contains("Checked 1 of 2 backups: ssd. nas was not connected.", vm.Verdict.Explanation);
        });
    }

    [Fact]
    public void ADriveThatDoesNotAnswer_LeavesTheAppUsableAndTheCheckCanBeCancelled()
    {
        Run(async (harness, vm, _) =>
        {
            using ManualResetEventSlim answer = new();
            harness.Volumes.Slow = ("nas", answer);
            try
            {
                Task run = vm.VerifyCommand.ExecuteAsync(null);
                Assert.True(vm.IsOperationActive);
                await WaitUntilAsync(() => vm.OperationStatusText == "Checking if the backups are connected..." &&
                    vm.Destinations[1].IsChecking);

                vm.ConfirmCancelCommand.Execute(null);
                await run.WaitAsync(_timeout);

                Assert.False(vm.IsOperationActive);
                Assert.False(vm.HasBackupQuestion);
                Assert.Equal(0, harness.Engine.RunCount);
                Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            }
            finally
            {
                answer.Set();
            }

            await BackupReadings.WaitAsync(vm);
            Assert.Equal(BackupAvailability.Connected, vm.Destinations[1].Availability);
            Assert.False(vm.IsOperationActive);
        });
    }

    [Fact]
    public void TheDriveOfARememberedBackup_IsNotTakenForTheCard()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            string drive = harness.CreateDirectory("T7");
            string photos = Path.Combine(drive, "Photos");
            harness.ViewModel.RestoreBackups(new Dictionary<string, SavedBackup>
            {
                [photos] = new() { Name = "Studio NAS", IsEnabled = true }
            });
            await BackupReadings.WaitAsync(harness.ViewModel);
            Assert.Equal("Not connected", harness.ViewModel.Destinations[0].UnavailableText);
            Directory.CreateDirectory(photos);

            harness.ChangeDrive(drive, DriveEventType.Inserted);
            await BackupReadings.WaitAsync(harness.ViewModel);

            Assert.Equal(string.Empty, harness.ViewModel.SourcePath);
            Assert.Null(harness.ViewModel.Destinations[0].UnavailableText);

            harness.ChangeDrive(harness.CardDir, DriveEventType.Inserted);
            Assert.Equal(harness.CardDir, harness.ViewModel.SourcePath);
        });
    }

    // The folder gets another path in the portal each time the app starts.
    [LinuxFact]
    public void ARememberedFolderOfTheDocumentPortal_IsRefused()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            vm.SourcePath = harness.CardDir;
            vm.RestoreBackups(new Dictionary<string, SavedBackup>
            {
                ["/run/user/1000/doc/1a2b3c4d/Photos"] = new() { Name = "Photos", IsEnabled = true }
            });

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(0, harness.Engine.RunCount);
            Assert.Equal("Blocked by Flatpak", vm.Destinations[0].UnavailableText);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Flatpak blocks direct access to 'Photos'.");
        });
    }

    [Fact]
    public void ANewName_IsShownInTheResultsAndKeepsThem()
    {
        Run(async (_, vm, _) =>
        {
            await vm.VerifyCommand.ExecuteAsync(null);
            vm.SelectedMediaItem = vm.AllItems[0];
            vm.IsInspectorOpen = false;

            Rename(vm.Destinations[1], " Studio\nNAS ");

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.EndsWith("Checked 2 backups: ssd and Studio NAS.", vm.Verdict.Explanation);
            Assert.Equal(["ssd", "Studio NAS"], vm.CheckedBackups.Select(backup => backup.Name));
            Assert.Equal(["ssd", "Studio NAS"], vm.CardMap?.Rows.Select(row => row.Destination.Name));
            Assert.Equal(
                ["ssd", "Studio NAS"],
                Assert.Single(vm.FilteredItems).DestinationComparisons.Select(backup => backup.DestinationName));
            Assert.Same(vm.AllItems[0], vm.SelectedMediaItem);
            Assert.False(vm.IsInspectorOpen);

            Rename(vm.Destinations[1], " ");
            Assert.Equal(BOTH_CHECKED, vm.Verdict.Explanation);
        });
    }

    private static void Run(Func<VerdictTestHarness, MainViewModel, string, Task> test) => UiThreadSimulator.Run(async () =>
    {
        using VerdictTestHarness harness = new();
        string nas = harness.CreateDirectory("nas");
        harness.WriteBackedUpPhoto("IMG_0001.JPG");
        harness.WritePhoto(nas, "IMG_0001.JPG");
        harness.ViewModel.SourcePath = harness.CardDir;
        harness.ViewModel.AddDestination(harness.BackupDir);
        harness.ViewModel.AddDestination(nas);
        await BackupReadings.WaitAsync(harness.ViewModel);
        await test(harness, harness.ViewModel, nas);
    });

    private static Task StartAsync(MainViewModel vm, string operation) =>
        (operation == "verify" ? vm.VerifyCommand : vm.ScanDuplicatesCommand).ExecuteAsync(null);

    private static void AssertNothingRan(VerdictTestHarness harness)
    {
        Assert.Equal(0, harness.Engine.RunCount);
        Assert.False(harness.DuplicateAudit.Entered.IsCompleted);
    }

    private static void Rename(BackupDestinationViewModel backup, string name)
    {
        backup.StartRenamingCommand.Execute(null);
        backup.NewName = name;
        backup.ApplyNewNameCommand.Execute(null);
    }

    private static Task WaitForResultsAsync(MainViewModel vm) => WaitUntilAsync(() =>
    {
        Avalonia.Threading.Dispatcher.CurrentDispatcher.RunJobs();
        return vm.HasResults && !vm.IsOperationActive;
    });

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(_timeout);
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }
}
