using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Every way the setup can change after a check. Each one has to take the results away, because an old "safe" about
/// another card, or about backups that are not there, costs photos. A new way belongs in <see cref="Changes"/>.
/// </summary>
public sealed class MainViewModelSetupChangeTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    public static TheoryData<string, string> Changes => new()
    {
        { "another card", "Source path changed" },
        { "no card", "Source path changed" },
        { "card drive removed", "Source drive was removed" },
        { "card drive inserted", "Source drive was remounted" },
        { "card folder gone", "The card was disconnected" },
        { "backup added", "Backup destinations changed" },
        { "backup removed", "Backup destinations changed" },
        { "all backups removed", "Backup destinations changed" },
        { "backup turned off", "Backup destination settings changed" },
        { "backup in another folder", "Backup destination settings changed" },
        { "backup drive removed", "ssd was disconnected" },
        { "backup drive inserted", "ssd was connected again" },
        { "backup folder gone", "ssd was disconnected" },
        { "backup on another drive", "ssd is on a different drive now" },
        { "check depth", "Verification mode changed" },
        { "file filter", "Filter preset changed" }
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void AfterASafeVerdict_TakesItAwayBeforeAnythingElseHearsOfTheChange(string change, string reason)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            await BackupReadings.WaitAsync(harness.ViewModel);
            MainViewModel vm = harness.ViewModel;
            List<bool> couldShowTheOldResult = [];
            vm.Setup.PropertyChanged += (_, _) => Record();
            vm.Setup.Destinations.CollectionChanged += (_, _) => Record();

            await ChangeAsync(harness, change);

            harness.AssertVerdictCleared();
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.Equal($"{reason}, so the last result no longer applies.", vm.Verdict.Explanation);
            Assert.DoesNotContain(true, couldShowTheOldResult);

            void Record() => couldShowTheOldResult.Add(
                vm.Verdict.Kind == SafetyVerdictKind.Safe || vm.ExportReportCommand.CanExecute("html"));
        });
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void DuringACheck_DiscardsItsResults(string change, string reason)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            harness.Engine.FinishGate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);
            await harness.Engine.Finishing.WaitAsync(_timeout);

            await ChangeAsync(harness, change);
            harness.Engine.FinishGate.Open();
            await run.WaitAsync(_timeout);

            harness.AssertVerdictCleared();
            Assert.Equal($"{reason}, so the last result no longer applies.", vm.Verdict.Explanation);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Inputs changed during verification.");
        });
    }

    // A duplicate scan has no verdict, but "No duplicates found" would be about other backups too.
    [Theory]
    [MemberData(nameof(Changes))]
    public void AfterADuplicateScan_TakesItsResultAway(string change, string reason)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);
            await BackupReadings.WaitAsync(vm);
            Assert.Equal(DuplicateState.NoneFound, vm.DuplicateState);

            await ChangeAsync(harness, change);

            Assert.Equal(DuplicateState.NotScanned, vm.DuplicateState);
            Assert.Equal($"{reason}, so the last result no longer applies.", vm.Verdict.Explanation);
        });
    }

    [Fact]
    public void ANewNameOrTheDuplicateOption_KeepsTheVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            SetupViewModel setup = harness.ViewModel.Setup;

            setup.ScanDuplicatesDuringVerification = true;
            setup.Destinations[0].Name = "Studio NAS";

            VerdictTestHarness.AssertSafeIsShown(harness.ViewModel);
        });
    }

    // Looks at the card that find nothing are reported each time, so they must not take a question away that is still open.
    [Fact]
    public void ACardThatIsStillMissing_KeepsTheQuestionAboutABackup()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            Directory.Delete(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(vm.HasBackupQuestion);

            Directory.Delete(harness.CardDir);
            vm.Setup.RefreshBackups();
            await WaitForCardAsync(vm);

            Assert.True(vm.HasBackupQuestion);
        });
    }

    private static async Task ChangeAsync(VerdictTestHarness harness, string change)
    {
        SetupViewModel setup = harness.ViewModel.Setup;
        BackupDestinationViewModel backup = setup.Destinations[0];
        switch (change)
        {
            case "another card":
                setup.SourcePath = harness.CreateDirectory("CARD_B");
                break;
            case "no card":
                setup.SourcePath = string.Empty;
                break;
            case "card drive removed":
                harness.ChangeDrive(harness.CardDir, DriveEventType.Removed);
                break;
            case "card drive inserted":
                harness.ChangeDrive(harness.CardDir, DriveEventType.Inserted);
                break;
            case "card folder gone":
                Directory.Delete(harness.CardDir, recursive: true);
                harness.ChangeDrive(harness.CreateDirectory("other"), DriveEventType.Removed);
                await WaitForCardAsync(harness.ViewModel);
                break;
            case "backup added":
                setup.AddDestination(harness.CreateDirectory("nas"));
                break;
            case "backup removed":
                setup.RemoveDestinationCommand.Execute(backup);
                break;
            case "all backups removed":
                setup.Destinations.Clear();
                break;
            case "backup turned off":
                backup.IsEnabled = false;
                break;
            case "backup in another folder":
                backup.RootPath = harness.CreateDirectory("nas");
                break;
            case "backup drive removed":
                harness.ChangeDrive(harness.BackupDir, DriveEventType.Removed);
                break;
            case "backup drive inserted":
                harness.ChangeDrive(harness.BackupDir, DriveEventType.Inserted);
                break;
            case "backup folder gone":
                Directory.Delete(harness.BackupDir, recursive: true);
                harness.ChangeDrive(harness.CreateDirectory("other"), DriveEventType.Removed);
                await BackupReadings.WaitAsync(harness.ViewModel);
                break;
            case "backup on another drive":
                harness.Volumes.Ids["ssd"] = "A6F4-C517";
                harness.ChangeDrive(harness.CreateDirectory("other"), DriveEventType.Removed);
                await BackupReadings.WaitAsync(harness.ViewModel);
                break;
            case "check depth":
                setup.SelectedMode = VerificationMode.Deep;
                break;
            case "file filter":
                setup.SelectedPreset = setup.FilterPresets[1];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown change");
        }
    }

    private static async Task WaitForCardAsync(MainViewModel vm)
    {
        using CancellationTokenSource timeout = new(_timeout);
        while (!vm.Setup.LatestCardLook.IsCompleted)
        {
            await Task.Delay(5, timeout.Token);
            Dispatcher.CurrentDispatcher.RunJobs();
        }
    }
}
