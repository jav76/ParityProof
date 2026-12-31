using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelCopyStateTests
{
    private static readonly string[] _missingPhotos = { "IMG_0001.JPG", "IMG_0002.JPG", "IMG_0003.JPG" };
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void CancelledCopy_StartsNoVerificationAndCanBeRepeated()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.Gate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Entered.WaitAsync(_timeout);
            vm.ConfirmCancelCommand.Execute(null);
            await copy.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "File copy cancelled by user.");
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            AssertCopyEndedWithoutVerification(harness);

            harness.Copier.Gate.Open();
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void FailedCopy_StartsNoVerificationAndCanBeRepeated()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.Gate.FailureToThrow = new IOException("Drive went offline");
            await vm.CopyMissingCommand.ExecuteAsync(null);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Error, "Backup copy failed: Drive went offline");
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            AssertCopyEndedWithoutVerification(harness);

            harness.Copier.Gate.FailureToThrow = null;
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void CopyToABackupFolderThatIsGone_CreatesNothingAndIsNeverSafe()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;
            Directory.Delete(harness.BackupDir, recursive: true);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.False(Directory.Exists(harness.BackupDir));
            Assert.False(harness.Copier.Entered.IsCompleted);
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.Equal("Nothing was copied. ssd is not connected.", vm.BackupQuestion?.Message);
        });
    }

    [Fact]
    public void CopyToABackupFolderThatGoesAway_CreatesNothingAndIsNeverSafe()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;
            harness.Copier.Gate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Entered.WaitAsync(_timeout);
            Directory.Delete(harness.BackupDir, recursive: true);

            harness.Copier.Gate.Open();
            await copy.WaitAsync(_timeout);

            Assert.False(Directory.Exists(harness.BackupDir));
            Assert.NotEqual(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Contains(
                "files not copied to 'ssd' (the folder is missing or cannot be reached)",
                vm.Notice?.Message);
        });
    }

    [Fact]
    public void CopyThatFailsForOneBackup_VerifiesAndStillNamesThatBackup()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            string secondBackup = harness.CreateDirectory("usb-stick");
            vm.Setup.AddDestination(secondBackup);
            await VerifyCardWithMissingPhotosAsync(harness);

            harness.Copier.UnwritableDestination = secondBackup;
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(2, harness.Engine.RunCount);
            Assert.Equal(SafetyVerdictKind.Partial, vm.Verdict.Kind);
            Assert.Equal(_missingPhotos.Length, vm.PartialCount);
            Assert.True(vm.CanStartCopy);
            Assert.Equal("Copy incomplete: 3 of 3 files not copied to 'usb-stick'.", vm.Notice?.Message);
            foreach (string photo in _missingPhotos)
            {
                Assert.True(File.Exists(Path.Combine(harness.BackupDir, photo)));
                Assert.False(File.Exists(Path.Combine(secondBackup, photo)));
            }
        });
    }

    [Fact]
    public void CancellingAsTheCopyFinishes_StartsNoVerification()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.FinishGate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Finishing.WaitAsync(_timeout);
            vm.ConfirmCancelCommand.Execute(null);
            harness.Copier.FinishGate.Open();
            await copy.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "File copy cancelled by user.");
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            AssertCopyEndedWithoutVerification(harness);
        });
    }

    [Fact]
    public void PausingAsTheCopyFinishes_PausesTheVerification()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.FinishGate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Finishing.WaitAsync(_timeout);
            await WaitUntilAsync(() => vm.Run.Display.Headline.StartsWith("Copying 3 of 3", StringComparison.Ordinal));
            vm.RequestPauseResumeCommand.Execute(null);
            harness.Copier.FinishGate.Open();
            await WaitUntilAsync(() => vm.Run.Display.IsPaused || copy.IsCompleted);

            Assert.True(vm.Run.Display.IsPaused);
            Assert.Equal("Check paused", vm.Run.Display.Headline);
            Assert.Equal("Running for less than 1 s.", vm.Run.Display.Totals);
            Assert.False(copy.IsCompleted);

            vm.RequestPauseResumeCommand.Execute(null);
            await copy.WaitAsync(_timeout);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    // Nothing about the backups is known after such a copy, so neither the old verdict nor "in progress" may stay.
    [Theory]
    [InlineData("card-removed")]
    [InlineData("card-folder-gone")]
    [InlineData("backup-removed")]
    public void InputsThatDisappearDuringTheCopy_EndTheRunWithoutAVerdict(string change)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.FinishGate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Finishing.WaitAsync(_timeout);
            switch (change)
            {
                case "card-removed":
                    RemoveCard(harness);
                    break;
                case "card-folder-gone":
                    Directory.Delete(harness.CardDir, recursive: true);
                    break;
                default:
                    vm.Setup.Destinations.Clear();
                    break;
            }

            harness.Copier.FinishGate.Open();
            await copy.WaitAsync(_timeout);

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.False(vm.IsOperationActive);
            Assert.Equal(1, harness.Engine.RunCount);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void CancelledCopyOfARemovedCard_LeavesNoVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.Gate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Entered.WaitAsync(_timeout);
            RemoveCard(harness);
            vm.ConfirmCancelCommand.Execute(null);
            await copy.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "File copy cancelled by user.");
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.Equal(1, harness.Engine.RunCount);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void BackupAddedDuringTheCopy_IsPartOfTheVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.FinishGate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Finishing.WaitAsync(_timeout);
            vm.Setup.AddDestination(harness.CreateDirectory("usb-stick"));
            harness.Copier.FinishGate.Open();
            await copy.WaitAsync(_timeout);

            Assert.Equal(SafetyVerdictKind.Partial, vm.Verdict.Kind);
            Assert.Equal(_missingPhotos.Length, vm.PartialCount);
        });
    }

    // The user has to learn about files that were not copied, whatever happens to the verification after it.
    [Theory]
    [InlineData("cancel", SafetyVerdictKind.NotChecked, NoticeSeverity.Warning, "Verification cancelled by user.")]
    [InlineData("fail", SafetyVerdictKind.NotChecked, NoticeSeverity.Error, "Verification failed: Drive went offline")]
    [InlineData("card-removed", SafetyVerdictKind.InputsChanged, NoticeSeverity.Warning, "Inputs changed")]
    public void CopyFailures_StayVisibleWhenTheVerificationDoesNotComplete(
        string ending,
        SafetyVerdictKind expectedKind,
        NoticeSeverity expectedSeverity,
        string expectedOutcome)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.UnwritableDestination = harness.BackupDir;
            harness.Engine.Gate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => harness.Engine.RunCount == 2);
            switch (ending)
            {
                case "cancel":
                    vm.ConfirmCancelCommand.Execute(null);
                    break;
                case "fail":
                    harness.Engine.Gate.FailureToThrow = new IOException("Drive went offline");
                    break;
                default:
                    RemoveCard(harness);
                    break;
            }

            harness.Engine.Gate.Open();
            await copy.WaitAsync(_timeout);

            Assert.Equal(expectedKind, vm.Verdict.Kind);
            VerdictTestHarness.AssertNotice(
                vm,
                expectedSeverity,
                $"Copy incomplete: 3 of 3 files not copied to 'ssd'. {expectedOutcome}");
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void CopyThatFailsForTwoBackups_NamesBothWithTheirOwnCounts()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            string secondBackup = harness.CreateDirectory("usb-stick");
            vm.Setup.AddDestination(secondBackup);
            await VerifyCardWithMissingPhotosAsync(harness);

            harness.Copier.ScriptedFailures = files =>
            [
                new CopyFailure(files[0].RelativePath, files[0].FullPath, harness.BackupDir, "Read error"),
                .. files.Select(file => new CopyFailure(file.RelativePath, file.FullPath, secondBackup, "Read-only drive"))
            ];
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(
                "Copy incomplete: 1 of 3 files not copied to 'ssd'; 3 of 3 files not copied to 'usb-stick'.",
                vm.Notice?.Message);
        });
    }

    [Fact]
    public void Copy_SkipsDisabledBackupsAndProtectedFiles()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            string disabledBackup = harness.CreateDirectory("usb-stick");
            vm.Setup.AddDestination(disabledBackup);
            vm.Setup.Destinations[0].IsEnabled = false;
            harness.WriteBackedUpPhoto("IMG_0009.JPG");
            await VerifyCardWithMissingPhotosAsync(harness);

            HashSet<string> headlines = [];
            vm.Run.PropertyChanged += (_, _) => headlines.Add(vm.Run.Display.Headline);
            await vm.CopyMissingCommand.ExecuteAsync(null).WaitAsync(_timeout);

            // The card has four files, and one of them is protected already.
            Assert.Contains("Copying 0 of 3 files", headlines);
            Assert.DoesNotContain("Copying 0 of 4 files", headlines);
            Assert.Empty(Directory.GetFileSystemEntries(disabledBackup));
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void ConfirmingAgainWhileCancelling_ClosesTheQuestion()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;
            harness.Copier.FinishGate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Finishing.WaitAsync(_timeout);
            vm.ConfirmCancelCommand.Execute(null);

            vm.RequestCancelCommand.Execute(null);
            Assert.True(vm.ShowCancelConfirmation);
            vm.ConfirmCancelCommand.Execute(null);

            Assert.False(vm.ShowCancelConfirmation);
            Assert.True(vm.IsCancelling);

            harness.Copier.FinishGate.Open();
            await copy.WaitAsync(_timeout);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "File copy cancelled by user.");
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void CopyFailures_AreNotRepeatedByTheNextVerification()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;
            harness.Copier.UnwritableDestination = harness.BackupDir;
            await vm.CopyMissingCommand.ExecuteAsync(null);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, "Copy incomplete: ");

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Null(vm.Notice);
        });
    }

    [Fact]
    public void CopyAndItsVerification_AreOneOperation()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;
            List<bool> activeStates = new();
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.IsOperationActive))
                {
                    activeStates.Add(vm.IsOperationActive);
                }
            };

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(new[] { true, false }, activeStates);
            Assert.Equal(2, harness.Engine.RunCount);
        });
    }

    [Fact]
    public void CancelQuestionOpenAsTheCopyFinishes_StaysOpenAndDescribesTheVerification()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.FinishGate.Close();
            harness.Engine.Gate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Finishing.WaitAsync(_timeout);
            vm.RequestCancelCommand.Execute(null);
            Assert.Equal("Any partial file transfer will be safely removed.", vm.CancelConfirmationMessage);
            string? shownMessage = null;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.CancelConfirmationMessage))
                {
                    shownMessage = vm.CancelConfirmationMessage;
                }
            };

            harness.Copier.FinishGate.Open();
            await WaitUntilAsync(() => harness.Engine.RunCount == 2);

            Assert.True(vm.ShowCancelConfirmation);
            Assert.Equal("Verification progress will stop immediately.", shownMessage);

            vm.ConfirmCancelCommand.Execute(null);
            await copy.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Verification cancelled by user.");
            Assert.False(vm.ShowCancelConfirmation);
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void CopyStoppedByTheSystem_IsShownAsAFailure()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            harness.Copier.Gate.FailureToThrow = new OperationCanceledException("The drive timed out");

            await harness.ViewModel.CopyMissingCommand.ExecuteAsync(null);

            VerdictTestHarness.AssertNotice(
                harness.ViewModel,
                NoticeSeverity.Error,
                "Backup copy failed: The drive timed out");
            AssertCopyEndedWithoutVerification(harness);
        });
    }

    [Fact]
    public void CopyProgress_IsShownForTheBatchAndForTheCurrentFile()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.Gate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            IProgress<CopyProgressInfo>? progress = await harness.Copier.Entered.WaitAsync(_timeout);

            Assert.Equal("Getting ready to copy", vm.Run.Display.Headline);
            Assert.Equal("Nothing changes on the card.", vm.Run.Display.Status);
            Assert.True(vm.Run.Display.IsIndeterminate);
            Assert.Equal(string.Empty, vm.Run.Display.CurrentItem);
            Assert.Equal("Copy started.", vm.Run.Announcement);

            CopyProgressInfo report = new(
                CurrentFileName: "DCIM/IMG_0002.JPG",
                TotalBytes: 4096,
                CopiedBytes: 1024,
                MegaBytesPerSecond: 87.5,
                EstimatedTimeRemaining: TimeSpan.FromSeconds(75),
                FilesCompleted: 1,
                TotalFiles: 3,
                CurrentFileBytes: 2048,
                CurrentFileCopiedBytes: 1024);
            progress!.Report(report);
            await Task.Yield();

            Assert.Equal("Copying 1 of 3 files", vm.Run.Display.Headline);
            Assert.Equal("Working out the time left, 88 MB/s overall.", vm.Run.Display.Status);
            Assert.Equal(25.0, vm.Run.Display.Percentage);
            Assert.False(vm.Run.Display.IsIndeterminate);
            Assert.Equal(
                ("Current file", "DCIM/IMG_0002.JPG (1.0 KB of 2.0 KB)"),
                (vm.Run.Display.CurrentItemLabel, vm.Run.Display.CurrentItem));
            Assert.StartsWith("1.0 KB of 4.0 KB. Running for ", vm.Run.Display.Totals);

            vm.RequestPauseResumeCommand.Execute(null);
            progress.Report(report with { IsPaused = true });
            await Task.Yield();

            Assert.True(vm.Run.Display.IsPaused);
            Assert.Equal("Copy paused", vm.Run.Display.Headline);
            Assert.Equal("1 of 3 files copied. Press Resume to continue.", vm.Run.Display.Status);

            vm.ConfirmCancelCommand.Execute(null);
            await copy.WaitAsync(_timeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "File copy cancelled by user.");
            Assert.Equal(string.Empty, vm.Run.Display.CurrentItem);
        });
    }

    private static void RemoveCard(VerdictTestHarness harness) =>
        harness.ChangeDrive(harness.CardDir, DriveEventType.Removed);

    private static void AssertCopyEndedWithoutVerification(VerdictTestHarness harness)
    {
        Assert.False(harness.ViewModel.IsOperationActive);
        Assert.Equal(1, harness.Engine.RunCount);
        Assert.Equal(_missingPhotos.Length, harness.ViewModel.MissingCount);
        Assert.True(harness.ViewModel.CanStartCopy);
    }

    private static async Task<VerdictTestHarness> VerifyCardWithMissingPhotosAsync()
    {
        VerdictTestHarness harness = new();
        await VerifyCardWithMissingPhotosAsync(harness);
        return harness;
    }

    private static async Task VerifyCardWithMissingPhotosAsync(VerdictTestHarness harness)
    {
        foreach (string photo in _missingPhotos)
        {
            harness.WritePhoto(harness.CardDir, photo);
        }

        harness.ViewModel.Setup.SourcePath = harness.CardDir;
        harness.ViewModel.Setup.AddDestination(harness.BackupDir);
        await harness.ViewModel.VerifyCommand.ExecuteAsync(null);

        Assert.Equal(_missingPhotos.Length, harness.ViewModel.MissingCount);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(stopwatch.Elapsed < _timeout, $"Condition not reached within {_timeout.TotalSeconds:F0}s");
            await Task.Delay(10);
        }
    }
}
