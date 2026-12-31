using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using ParityProof.App.Preferences;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;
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
            List<string> announcements = RecordAnnouncements(vm);

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(0, harness.Engine.RunCount);
            Assert.False(vm.HasResults);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.Null(vm.CheckFacts);
            Assert.Equal(["Check started.", "Check not done."], announcements);
            Assert.Equal("nas is not connected.", vm.BackupQuestion?.Message);
            Assert.Equal(
                "Connect it to continue. You can also turn it off for this run. The result will say so.",
                vm.BackupQuestion?.Detail);

            await vm.TurnOffForThisRunCommand.ExecuteAsync(null);

            Assert.Equal("Check ended.", vm.Run.Announcement);
            Assert.False(vm.HasBackupQuestion);
            Assert.Equal(SafetyVerdictKind.NotFullyChecked, vm.Verdict.Kind);
            Assert.Equal("Not every backup was checked", vm.Verdict.Headline);
            Assert.Contains("Checked 1 of 2 backups: ssd. nas was not connected.", vm.Verdict.Explanation);
            Assert.Equal(["ssd"], vm.CheckedBackups.Select(backup => backup.Name));
            Assert.True(vm.Setup.Destinations[1].IsEnabled);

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
            Assert.Equal("Not connected", vm.Setup.Destinations[1].UnavailableText);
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
                    vm.Setup.RefreshBackups();
                    break;
            }

            await WaitForResultsAsync(vm);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal(BOTH_CHECKED, vm.Verdict.Explanation);
            Assert.Null(vm.Setup.Destinations[1].UnavailableText);
            Assert.False(vm.HasBackupQuestion);
        });
    }

    [Fact]
    public void ABackupThatWasTurnedOffBefore_IsNotAskedAboutButNamed()
    {
        Run(async (_, vm, nas) =>
        {
            Directory.Delete(nas, recursive: true);
            vm.Setup.Destinations[1].IsEnabled = false;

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

            vm.Setup.RefreshBackups();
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

            Assert.Equal(BackupAvailability.Connected, vm.Setup.Destinations[1].Availability);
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
            Assert.Equal("Check not done.", vm.Run.Announcement);
        });
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("duplicates")]
    public void ADifferentDriveAtThePathOfABackup_IsNotUsedWithoutAsking(string operation)
    {
        Run(async (harness, vm, nas) =>
        {
            vm.Setup.Destinations[1].VolumeId = FIRST_ID;
            harness.Volumes.Ids["nas"] = SECOND_ID;

            await StartAsync(vm, operation);

            AssertNothingRan(harness);
            Assert.Equal("nas is on a different drive than before.", vm.BackupQuestion?.Message);
            Assert.Equal(
                $"Connect the right drive to continue, or use this one if {nas} is the right folder. " +
                "You can also turn it off for this run. The result will say so.",
                vm.BackupQuestion?.Detail);
            Assert.Equal("Different drive", vm.Setup.Destinations[1].UnavailableText);
            Assert.False(vm.Setup.Destinations[1].HasSpaceInfo);

            await vm.UseDifferentDriveCommand.ExecuteAsync(null);

            Assert.False(vm.HasBackupQuestion);
            Assert.Equal(SECOND_ID, vm.Setup.Destinations[1].VolumeId);
            Assert.True(vm.Setup.Destinations[1].HasSpaceInfo);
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
            vm.Setup.Destinations[1].VolumeId = null;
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
            vm.Setup.Destinations[0].VolumeId = null;

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal(harness.BackupDir, vm.Setup.Destinations[0].PathDescription);
            Assert.StartsWith($"{nas}\nThis drive has no ID", vm.Setup.Destinations[1].PathDescription);
        });
    }

    [Fact]
    public void AcceptingTheDriveOnTheCard_ContinuesTheCheck()
    {
        Run(async (harness, vm, _) =>
        {
            harness.Volumes.Ids["nas"] = SECOND_ID;
            vm.Setup.Destinations[1].VolumeId = FIRST_ID;
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(vm.HasBackupQuestion);

            vm.Setup.Destinations[1].UseThisDriveCommand.Execute(null);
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
                await WaitUntilAsync(() => vm.Run.Display.Headline == "Checking if the backups are connected" &&
                    vm.Setup.Destinations[1].IsChecking);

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
            Assert.Equal(BackupAvailability.Connected, vm.Setup.Destinations[1].Availability);
            Assert.False(vm.IsOperationActive);
        });
    }

    // A drive event starts a newer look at every backup, also when it is about another drive. The older look then ends
    // without being shown, and the backup still says what it said before.
    [Fact]
    public void ADriveEventAtTheStartOfACopy_DoesNotLetItUseADifferentDrive()
    {
        Run(async (harness, vm, nas) =>
        {
            await VerifyCardWithPhotoToCopyAsync(harness, vm);
            harness.Volumes.Ids["nas"] = SECOND_ID;

            await RunWithDriveEventAtTheStartAsync(harness, vm.CopyMissingCommand, isAnswerSlow: false);

            Assert.False(harness.Copier.Entered.IsCompleted);
            Assert.False(File.Exists(Path.Combine(nas, "IMG_0002.JPG")));
            Assert.Equal("Nothing was copied. nas is on a different drive than before.", vm.BackupQuestion?.Message);
        });
    }

    [Fact]
    public void ADriveEventAtTheStartOfACheck_DoesNotMakeASlowBackupLookDisconnected()
    {
        Run(async (harness, vm, _) =>
        {
            await RunWithDriveEventAtTheStartAsync(harness, vm.VerifyCommand, isAnswerSlow: true);

            Assert.False(vm.HasBackupQuestion);
            Assert.Equal(1, harness.Engine.RunCount);
            Assert.Equal(BOTH_CHECKED, vm.Verdict.Explanation);
        });
    }

    [Fact]
    public void ADifferentDriveThatIsUnplugged_CannotBeAcceptedAnymore()
    {
        Run(async (harness, vm, nas) =>
        {
            BackupDestinationViewModel backup = vm.Setup.Destinations[1];
            backup.VolumeId = FIRST_ID;
            harness.Volumes.Ids["nas"] = SECOND_ID;
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(vm.BackupQuestion?.IsAboutADifferentDrive);

            await UnplugAsync(vm, nas);

            Assert.Equal("nas is not connected.", vm.BackupQuestion?.Message);
            Assert.Equal(
                "Connect it to continue. You can also turn it off for this run. The result will say so.",
                vm.BackupQuestion?.Detail);
            Assert.False(vm.BackupQuestion?.IsAboutADifferentDrive);
            await vm.UseDifferentDriveCommand.ExecuteAsync(null);
            backup.UseThisDriveCommand.Execute(null);
            Assert.Equal(FIRST_ID, backup.VolumeId);
            Assert.Equal("Not connected", backup.UnavailableText);

            harness.Volumes.Ids.Clear();
            Directory.Move(nas + " unplugged", nas);
            await vm.RetryWithBackupsCommand.ExecuteAsync(null);

            Assert.Equal("nas is on a different drive than before.", vm.BackupQuestion?.Message);
            AssertNothingRan(harness);
        });
    }

    [Fact]
    public void ACopyRefusedForADifferentDrive_NamesTheReasonAndStillSaysThatNothingWasCopiedWhenItIsUnplugged()
    {
        Run(async (harness, vm, nas) =>
        {
            await VerifyCardWithPhotoToCopyAsync(harness, vm);
            harness.Volumes.Ids["nas"] = SECOND_ID;

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal("nas is on a different drive now, so the last result no longer applies.", vm.Verdict.Explanation);
            Assert.Equal("Nothing was copied. nas is on a different drive than before.", vm.BackupQuestion?.Message);
            Assert.Equal("Copy not done.", vm.Run.Announcement);

            await UnplugAsync(vm, nas);

            Assert.Equal("Nothing was copied. nas is not connected.", vm.BackupQuestion?.Message);
            Assert.EndsWith("The card is then checked again.", vm.BackupQuestion?.Detail);

            harness.Volumes.Ids["nas"] = FIRST_ID;
            Directory.Move(nas + " unplugged", nas);
            await vm.RetryWithBackupsCommand.ExecuteAsync(null);

            Assert.False(harness.Copier.Entered.IsCompleted);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            Assert.True(vm.CanStartCopy);
        });
    }

    [Fact]
    public void ACopyRefusedForAMissingBackup_NamesTheReason()
    {
        Run(async (harness, vm, nas) =>
        {
            await VerifyCardWithPhotoToCopyAsync(harness, vm);
            Directory.Delete(nas, recursive: true);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal("nas was disconnected, so the last result no longer applies.", vm.Verdict.Explanation);
            Assert.False(vm.HasResults);
        });
    }

    // On Windows, the card can get the drive letter that the drive of the backup had.
    [Theory]
    [InlineData("nas", "Different drive")]
    [InlineData("nas/Photos", "Not connected")]
    public void ACardAtThePathOfABackup_IsExplainedAndNeverCheckedAgainstItself(string folder, string availability)
    {
        Run(async (harness, vm, card) =>
        {
            BackupDestinationViewModel backup = vm.Setup.Destinations[1];
            backup.RootPath = Path.Combine(harness.RootDir, folder);
            backup.VolumeId = FIRST_ID;
            harness.Volumes.Ids["nas"] = SECOND_ID;
            harness.ChangeDrive(card, DriveEventType.Inserted);
            await BackupReadings.WaitAsync(vm);
            Assert.Equal(availability, backup.UnavailableText);
            vm.Setup.SourcePath = card;

            await vm.VerifyCommand.ExecuteAsync(null);

            AssertNothingRan(harness);
            Assert.Equal(
                "nas is not connected, and the card is at its path now. Clear the checkbox of nas to check the card without it.",
                backup.Problem);

            backup.IsEnabled = false;
            Assert.Null(backup.Problem);
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.EndsWith("Checked 1 of 2 backups: ssd. nas was turned off.", vm.Verdict.Explanation);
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
            harness.ViewModel.Setup.RestoreBackups(new Dictionary<string, SavedBackup>
            {
                [photos] = new() { Name = "Studio NAS", IsEnabled = true }
            });
            await BackupReadings.WaitAsync(harness.ViewModel);
            Assert.Equal("Not connected", harness.ViewModel.Setup.Destinations[0].UnavailableText);
            Directory.CreateDirectory(photos);

            harness.ChangeDrive(drive, DriveEventType.Inserted);
            await BackupReadings.WaitAsync(harness.ViewModel);

            Assert.Equal(string.Empty, harness.ViewModel.Setup.SourcePath);
            Assert.Null(harness.ViewModel.Setup.Destinations[0].UnavailableText);

            harness.ChangeDrive(harness.CardDir, DriveEventType.Inserted);
            Assert.Equal(harness.CardDir, harness.ViewModel.Setup.SourcePath);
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
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.RestoreBackups(new Dictionary<string, SavedBackup>
            {
                ["/run/user/1000/doc/1a2b3c4d/Photos"] = new() { Name = "Photos", IsEnabled = true }
            });

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(0, harness.Engine.RunCount);
            Assert.Equal("Blocked by Flatpak", vm.Setup.Destinations[0].UnavailableText);
            Assert.StartsWith("Flatpak blocks direct access to 'Photos'.", vm.Setup.Destinations[0].Problem);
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

            Rename(vm.Setup.Destinations[1], " Studio\nNAS ");

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.EndsWith("Checked 2 backups: ssd and Studio NAS.", vm.Verdict.Explanation);
            Assert.Equal(["ssd", "Studio NAS"], vm.CheckedBackups.Select(backup => backup.Name));
            Assert.Equal(["ssd", "Studio NAS"], vm.CardMap?.Rows.Select(row => row.Destination.Name));
            Assert.Equal(
                ["ssd", "Studio NAS"],
                Assert.Single(vm.FilteredItems).DestinationComparisons.Select(backup => backup.DestinationName));
            Assert.Same(vm.AllItems[0], vm.SelectedMediaItem);
            Assert.False(vm.IsInspectorOpen);

            Rename(vm.Setup.Destinations[1], " ");
            Assert.Equal(BOTH_CHECKED, vm.Verdict.Explanation);
        });
    }

    // A hard disk that has to spin up first answers late. Only the drive that was unplugged is not connected.
    [Fact]
    public void ADifferentDriveThatIsUnpluggedWhileAnotherBackupIsSlow_IsTheOnlyOneInTheQuestion()
    {
        Run(async (harness, vm, nas) =>
        {
            vm.Setup.Destinations[1].VolumeId = FIRST_ID;
            harness.Volumes.Ids["nas"] = SECOND_ID;
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(vm.BackupQuestion?.IsAboutADifferentDrive);

            using ManualResetEventSlim answer = new();
            harness.Volumes.Slow = ("ssd", answer);
            try
            {
                vm.Setup.RefreshBackups();
                await WaitUntilAsync(() => vm.Setup.Destinations[0].IsChecking);
                Directory.Move(nas, nas + " unplugged");
                harness.ChangeDrive(nas, DriveEventType.Removed);
                await WaitUntilAsync(() => vm.Setup.Destinations[1].Availability == BackupAvailability.NotConnected);

                Assert.Equal("nas is on a different drive than before.", vm.BackupQuestion?.Message);
            }
            finally
            {
                answer.Set();
            }

            await BackupReadings.WaitAsync(vm);

            Assert.Equal("nas is not connected.", vm.BackupQuestion?.Message);
            Assert.True(vm.BackupQuestion?.CanTurnOff);
            AssertNothingRan(harness);
        });
    }

    [Fact]
    public void BackupsWithTheSameFolderName_AreToldApartInTheQuestionAndInTheVerdict()
    {
        Run(async (harness, vm, _) =>
        {
            string first = harness.CreateDirectory("T7/Photos");
            string second = harness.CreateDirectory("LaCie/Photos");
            vm.Setup.AddDestination(first);
            vm.Setup.AddDestination(second);
            Directory.Delete(first);
            Directory.Delete(second);

            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal("T7/Photos, LaCie/Photos are not connected.", vm.BackupQuestion?.Message);

            Rename(vm.Setup.Destinations[3], "Studio NAS");
            Assert.Equal("Photos, Studio NAS are not connected.", vm.BackupQuestion?.Message);
            Rename(vm.Setup.Destinations[3], "Photos");

            Directory.CreateDirectory(first);
            Directory.CreateDirectory(second);
            vm.Setup.RefreshBackups();
            await WaitForResultsAsync(vm);
            harness.ChangeDrive(second, DriveEventType.Removed);
            Assert.Equal("LaCie/Photos was disconnected, so the last result no longer applies.", vm.Verdict.Explanation);
        });
    }

    [Fact]
    public void ANewNameDuringTheQuestionAboutARefusedCopy_ChangesOnlyTheName()
    {
        Run(async (harness, vm, nas) =>
        {
            await VerifyCardWithPhotoToCopyAsync(harness, vm);
            Directory.Move(nas, nas + " unplugged");
            await vm.CopyMissingCommand.ExecuteAsync(null);
            Assert.Equal("Nothing was copied. nas is not connected.", vm.BackupQuestion?.Message);

            Rename(vm.Setup.Destinations[1], "Studio NAS");

            Assert.Equal("Nothing was copied. Studio NAS is not connected.", vm.BackupQuestion?.Message);
            Assert.Equal(
                "Connect it to continue. You can also turn it off for this run. The result will say so. The card is then checked again.",
                vm.BackupQuestion?.Detail);
        });
    }

    // The copy takes space, so the same number of bytes may not fit a second time. It does not have to.
    [Fact]
    public void SpaceThatTheCopyNeeded_IsNotMissedAfterwards()
    {
        Run(async (harness, vm, _) =>
        {
            BackupFolder nearlyFull = new(IsConnected: true, VolumeId: null, TotalBytes: 1024 * 1024, FreeBytes: 1024);
            BackupDestinationViewModel backup = vm.Setup.Destinations[0];
            harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");
            await vm.VerifyCommand.ExecuteAsync(null);
            await BackupReadings.WaitAsync(vm);
            backup.Show(nearlyFull, blockedReason: string.Empty);
            Assert.Equal("Insufficient space: needs 64 KB, only 1 KB free", backup.CapacityWarningText);

            await vm.CopyMissingCommand.ExecuteAsync(null);
            await BackupReadings.WaitAsync(vm);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            backup.Show(nearlyFull, blockedReason: string.Empty);

            Assert.False(backup.HasCapacityWarning);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANewName_IsShownInTheDuplicatesToo(bool hasVerdict)
    {
        Run(async (harness, vm, nas) =>
        {
            File.Copy(Path.Combine(nas, "IMG_0001.JPG"), Path.Combine(nas, "IMG_0001 copy.JPG"));
            if (hasVerdict)
            {
                await vm.VerifyCommand.ExecuteAsync(null);
            }

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);
            Assert.Equal(["nas", "nas", "ssd"], ShownNames());

            Rename(vm.Setup.Destinations[1], "Studio NAS");

            Assert.Equal(["ssd", "Studio NAS", "Studio NAS"], ShownNames());
            Assert.Equal(1, vm.DuplicateFilesCount);
            Assert.Equal(hasVerdict ? SafetyVerdictKind.Safe : SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.Equal(
                hasVerdict ? ["ssd", "Studio NAS", "Studio NAS"] : null,
                vm.LastVerificationSummary?.DuplicateAnalysis?.Groups.Single().Files
                    .Select(file => file.DestinationName).Order(StringComparer.OrdinalIgnoreCase));

            IEnumerable<string> ShownNames() => Assert.Single(vm.FilteredDuplicateGroups).Files
                .Select(file => file.DestinationName).Order(StringComparer.OrdinalIgnoreCase);
        });
    }

    private static void Run(Func<VerdictTestHarness, MainViewModel, string, Task> test) => UiThreadSimulator.Run(async () =>
    {
        using VerdictTestHarness harness = new();
        string nas = harness.CreateDirectory("nas");
        harness.WriteBackedUpPhoto("IMG_0001.JPG");
        harness.WritePhoto(nas, "IMG_0001.JPG");
        harness.ViewModel.Setup.SourcePath = harness.CardDir;
        harness.ViewModel.Setup.AddDestination(harness.BackupDir);
        harness.ViewModel.Setup.AddDestination(nas);
        await BackupReadings.WaitAsync(harness.ViewModel);
        await test(harness, harness.ViewModel, nas);
    });

    private static List<string> RecordAnnouncements(MainViewModel vm)
    {
        List<string> announcements = [];
        vm.Run.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunViewModel.Announcement))
            {
                announcements.Add(vm.Run.Announcement);
            }
        };
        return announcements;
    }

    private static Task StartAsync(MainViewModel vm, string operation) =>
        (operation == "verify" ? vm.VerifyCommand : vm.ScanDuplicatesCommand).ExecuteAsync(null);

    // Both backups have IMG_0001, and neither has IMG_0002. The app knows the drive of "nas".
    private static async Task VerifyCardWithPhotoToCopyAsync(VerdictTestHarness harness, MainViewModel vm)
    {
        harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");
        harness.Volumes.Ids["nas"] = FIRST_ID;
        vm.Setup.Destinations[1].VolumeId = null;
        await vm.VerifyCommand.ExecuteAsync(null);
        await BackupReadings.WaitAsync(vm);
        Assert.Equal(FIRST_ID, vm.Setup.Destinations[1].VolumeId);
        Assert.True(vm.CanStartCopy);
    }

    /// <summary>
    /// Another drive is plugged in while the operation looks at "nas". The first look ends long before the newer one.
    /// </summary>
    private static async Task RunWithDriveEventAtTheStartAsync(
        VerdictTestHarness harness,
        IAsyncRelayCommand command,
        bool isAnswerSlow)
    {
        using ManualResetEventSlim firstAnswer = new();
        using ManualResetEventSlim secondAnswer = new();
        try
        {
            harness.Volumes.Slow = ("nas", firstAnswer);
            Task run = command.ExecuteAsync(null);
            await WaitUntilAsync(() => harness.Volumes.SlowLookCount == 1);

            harness.Volumes.Slow = ("nas", secondAnswer);
            harness.ChangeDrive(harness.CreateDirectory("other"), DriveEventType.Inserted);
            await WaitUntilAsync(() => harness.Volumes.SlowLookCount == 2 &&
                (!isAnswerSlow || harness.ViewModel.Setup.Destinations[1].IsChecking));

            // Long enough for a decision that does not wait for the newer look.
            firstAnswer.Set();
            await Task.WhenAny(run, Task.Delay(200));
            secondAnswer.Set();
            await WaitUntilAsync(() => run.IsCompleted);
        }
        finally
        {
            firstAnswer.Set();
            secondAnswer.Set();
            await BackupReadings.WaitAsync(harness.ViewModel);
        }
    }

    private static async Task UnplugAsync(MainViewModel vm, string backup)
    {
        Directory.Move(backup, backup + " unplugged");
        vm.Setup.RefreshBackups();
        await BackupReadings.WaitAsync(vm);
    }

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
        vm.HasResults && !vm.IsOperationActive);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(_timeout);
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
            Dispatcher.CurrentDispatcher.RunJobs();
        }
    }
}
