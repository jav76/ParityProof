using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelOperationStateTests
{
    private const string RESUME_BUTTON_TEXT = "Resume";
    private const string PAUSE_BUTTON_TEXT = "Pause";
    private const string DUPLICATE_SCAN_PAUSED = "Duplicate scan paused";
    private const string CHECK_RUNNING = @"^(Looking for files|Checking \d+ of \d files)$";
    private const string DUPLICATE_SCAN_RUNNING = @"^(Looking for duplicates|Comparing \d+ of \d files)$";
    private const string COPY_RUNNING = @"^(Getting ready to copy|Copying \d+ of \d files?)$";
    private const string DUPLICATE_SCAN_COMPLETE = "Duplicate scan complete: ";
    private const string BACKED_UP_PHOTO = "IMG_0001.JPG";
    private const int POLL_INTERVAL_MS = 10;

    // Several missing files give the copier more than one file boundary at which to observe a pause.
    private static readonly string[] _missingPhotos = { "IMG_0002.JPG", "IMG_0003.JPG", "IMG_0004.JPG" };

    // Same-size photos on the card and the backup, so the duplicate analyzer has candidates to hash.
    private static readonly string[] _backedUpPhotos = { "IMG_0001.JPG", "IMG_0002.JPG", "IMG_0003.JPG" };
    private static readonly TimeSpan _stateTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _completionTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void OperationCommands_WhileAnOperationIsActive_CannotExecute()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            await VerifyCardWithMissingPhotosAsync(harness);
            Assert.True(vm.CopyMissingCommand.CanExecute(null));

            harness.DuplicateAudit.Gate.Close();
            Task audit = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            Assert.True(vm.IsOperationActive);

            Assert.False(vm.VerifyCommand.CanExecute(null));
            Assert.False(vm.ScanDuplicatesCommand.CanExecute(null));
            Assert.False(vm.CopyMissingCommand.CanExecute(null));

            harness.DuplicateAudit.Gate.Open();
            await audit.WaitAsync(_completionTimeout);

            Assert.False(vm.IsOperationActive);
            Assert.True(vm.VerifyCommand.CanExecute(null));
            Assert.True(vm.ScanDuplicatesCommand.CanExecute(null));
            Assert.True(vm.CopyMissingCommand.CanExecute(null));
        });
    }

    // Key bindings and buttons re-query CanExecute only when CanExecuteChanged is raised. A command that runs
    // raises it for itself, so each case checks the commands of the operations that are not running.
    [Theory]
    [InlineData("verify")]
    [InlineData("duplicate-audit")]
    public void OperationCommands_RaiseCanExecuteChanged_WhenAnOperationStartsAndEnds(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            await VerifyCardWithMissingPhotosAsync(harness);

            string[] names = { "VerifyCommand", "ScanDuplicatesCommand", "CopyMissingCommand", "ResetPreferencesCommand" };
            IRelayCommand[] commands =
            {
                vm.VerifyCommand, vm.ScanDuplicatesCommand, vm.CopyMissingCommand, vm.ResetPreferencesCommand
            };
            int[] raisedCounts = new int[commands.Length];
            for (int i = 0; i < commands.Length; i++)
            {
                int index = i;
                commands[i].CanExecuteChanged += (_, _) => raisedCounts[index]++;
            }

            (OperationGate gate, IAsyncRelayCommand runCommand) = operation switch
            {
                "verify" => (harness.Engine.Gate, vm.VerifyCommand),
                "duplicate-audit" => (harness.DuplicateAudit.Gate, vm.ScanDuplicatesCommand),
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation")
            };

            gate.Close();
            Task run = runCommand.ExecuteAsync(null);

            for (int i = 0; i < commands.Length; i++)
            {
                Assert.True(raisedCounts[i] > 0, $"{names[i]}.CanExecuteChanged was not raised when {operation} started");
                Assert.False(commands[i].CanExecute(null), $"{names[i]} is executable while {operation} runs");
            }

            Array.Clear(raisedCounts);
            gate.Open();
            await run.WaitAsync(_completionTimeout);

            for (int i = 0; i < commands.Length; i++)
            {
                Assert.True(raisedCounts[i] > 0, $"{names[i]}.CanExecuteChanged was not raised when {operation} ended");
                Assert.True(commands[i].CanExecute(null), $"{names[i]} is not executable after {operation} ended");
            }
        });
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("copy")]
    public void ShortcutDuringPausedDuplicateAudit_DoesNotStartASecondOperation(string shortcut)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            await VerifyCardWithMissingPhotosAsync(harness);

            harness.DuplicateAudit.Gate.Close();
            Task audit = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            vm.RequestPauseResumeCommand.Execute(null);

            IAsyncRelayCommand command = shortcut switch
            {
                "verify" => vm.VerifyCommand,
                "copy" => vm.CopyMissingCommand,
                _ => throw new ArgumentOutOfRangeException(nameof(shortcut), shortcut, "Unknown shortcut")
            };
            Task secondRun = command.ExecuteAsync(null);
            await secondRun.WaitAsync(_completionTimeout);

            Assert.StartsWith("Looking for duplicates", vm.Run.Display.Headline);
            Assert.True(vm.IsOperationActive);
            Assert.False(command.CanExecute(null));

            vm.ConfirmCancelCommand.Execute(null);
            await audit.WaitAsync(_stateTimeout);

            Assert.False(vm.IsOperationActive);
            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Duplicate scan cancelled by user.");
            foreach (string photo in _missingPhotos)
            {
                Assert.False(File.Exists(Path.Combine(harness.BackupDir, photo)));
            }
        });
    }

    [Fact]
    public void DuplicateAuditRequestedDuringVerification_IsIgnored()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto(BACKED_UP_PHOTO);
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);

            harness.Engine.Gate.Close();
            Task verify = vm.VerifyCommand.ExecuteAsync(null);

            Task audit = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            await audit.WaitAsync(_completionTimeout);

            Assert.Equal("Looking for files", vm.Run.Display.Headline);
            Assert.True(vm.IsOperationActive);

            harness.Engine.Gate.Open();
            await verify.WaitAsync(_completionTimeout);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void VerifyShortcutDuringPostCopyVerification_IsIgnoredAndTheReverifyStillRuns()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            await VerifyCardWithMissingPhotosAsync(harness);

            harness.Engine.Gate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => vm.Run.Display.Headline == "Looking for files" && vm.IsOperationActive);

            Assert.False(vm.VerifyCommand.CanExecute(null));
            Task secondVerify = vm.VerifyCommand.ExecuteAsync(null);
            Assert.True(secondVerify.IsCompleted);

            harness.Engine.Gate.Open();
            await copy.WaitAsync(_completionTimeout);

            Assert.False(vm.IsOperationActive);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            foreach (string photo in _missingPhotos)
            {
                Assert.True(File.Exists(Path.Combine(harness.BackupDir, photo)));
            }
        });
    }

    [Theory]
    [InlineData("verify", "Check paused", CHECK_RUNNING)]
    [InlineData("duplicate-audit", DUPLICATE_SCAN_PAUSED, DUPLICATE_SCAN_RUNNING)]
    [InlineData("copy", "Copy paused", COPY_RUNNING)]
    public void PausingAnOperation_ReachesPausedStateAndResumesToCompletion(
        string operation,
        string pausedHeadline,
        string runningHeadline)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            StageCardWithMissingPhotos(harness);
            IAsyncRelayCommand command = operation switch
            {
                "verify" => vm.VerifyCommand,
                "duplicate-audit" => vm.ScanDuplicatesCommand,
                "copy" => vm.CopyMissingCommand,
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation")
            };
            Func<Task> prepareAsync = operation == "copy"
                ? harness.VerifyCardWithNewPhotoAsync
                : () => Task.CompletedTask;

            Task run = await OperationPauser.StartAndPauseAsync(
                vm,
                pausedHeadline,
                prepareAsync,
                () => command.ExecuteAsync(null));

            Assert.True(vm.Run.Display.CanPauseOrResume);
            Assert.Equal(RESUME_BUTTON_TEXT, vm.Run.Display.PauseButtonText);
            Assert.Equal(pausedHeadline, vm.Run.Display.Headline);
            Assert.False(run.IsCompleted);

            vm.RequestPauseResumeCommand.Execute(null);

            Assert.Matches(runningHeadline, vm.Run.Display.Headline);
            Assert.True(vm.IsOperationActive);
            Assert.False(vm.Run.Display.IsPaused);
            Assert.Equal(PAUSE_BUTTON_TEXT, vm.Run.Display.PauseButtonText);

            await run.WaitAsync(_completionTimeout);

            Assert.False(vm.IsOperationActive);
            switch (operation)
            {
                case "verify":
                    Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
                    break;
                case "duplicate-audit":
                    VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, DUPLICATE_SCAN_COMPLETE);
                    break;
                case "copy":
                    Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
                    break;
            }
        });
    }

    // The pause is requested at analyzer entry, after the scans and their periodic progress reporter have stopped,
    // so only the duplicate analyzer can report it.
    [Theory]
    [InlineData("duplicate-audit", DUPLICATE_SCAN_PAUSED, DUPLICATE_SCAN_RUNNING)]
    [InlineData("verify-with-duplicate-scan", "Check paused", DUPLICATE_SCAN_RUNNING)]
    public void PausingInTheDuplicateAnalyzer_ReachesPausedStateAndResumesToCompletion(
        string operation,
        string pausedHeadline,
        string runningHeadline)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            foreach (string photo in _backedUpPhotos)
            {
                harness.WriteBackedUpPhoto(photo);
            }

            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            vm.Setup.SelectedMode = VerificationMode.Full;
            vm.Setup.ScanDuplicatesDuringVerification = operation == "verify-with-duplicate-scan";

            harness.DuplicateAudit.Gate.Close();
            Task run = operation switch
            {
                "duplicate-audit" => vm.ScanDuplicatesCommand.ExecuteAsync(null),
                "verify-with-duplicate-scan" => vm.VerifyCommand.ExecuteAsync(null),
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation")
            };
            await harness.DuplicateAudit.Entered.WaitAsync(_stateTimeout);

            vm.RequestPauseResumeCommand.Execute(null);
            harness.DuplicateAudit.Gate.Open();
            await WaitUntilAsync(() => vm.Run.Display.IsPaused);

            Assert.True(vm.Run.Display.CanPauseOrResume);
            Assert.Equal(RESUME_BUTTON_TEXT, vm.Run.Display.PauseButtonText);
            Assert.Equal(pausedHeadline, vm.Run.Display.Headline);
            Assert.False(run.IsCompleted);

            vm.RequestPauseResumeCommand.Execute(null);
            Assert.Matches(runningHeadline, vm.Run.Display.Headline);
            await run.WaitAsync(_completionTimeout);

            Assert.False(vm.IsOperationActive);
            if (operation == "duplicate-audit")
            {
                VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, DUPLICATE_SCAN_COMPLETE);
            }
            else
            {
                Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
                Assert.NotNull(vm.LastVerificationSummary?.DuplicateAnalysis);
            }
        });
    }

    // A short check ends before its last report is shown, so the strips would look unfinished while duplicates are compared.
    [Fact]
    public void WhileACheckLooksForDuplicates_EveryFileCountsAsChecked()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            harness.WriteBackedUpPhoto("IMG_0002.JPG");
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            vm.Setup.ScanDuplicatesDuringVerification = true;
            List<ParityStripProgress> lanes = [];
            vm.Run.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RunViewModel.Display) && vm.Run.Display.Headline == "Looking for duplicates")
                {
                    lanes.Add(Assert.Single(vm.StripProgress!));
                }
            };

            await vm.VerifyCommand.ExecuteAsync(null).WaitAsync(_completionTimeout);

            Assert.NotEmpty(lanes);
            Assert.All(lanes, lane =>
            {
                Assert.Equal("ssd", lane.BackupName);
                Assert.Equal([MediaStatus.Verified, MediaStatus.Verified], lane.Cells!.Select(cell => cell.Status));
            });
        });
    }

    // Progress is queued to the UI thread, so a report the engine posted before the user paused or resumed can
    // arrive afterwards. The gated analyzer holds the audit while the test posts those reports itself.
    [Fact]
    public void StaleProgressReports_DoNotOverrideThePauseStateTheUserChose()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            StageCardWithMissingPhotos(harness);

            harness.DuplicateAudit.Gate.Close();
            Task audit = vm.ScanDuplicatesCommand.ExecuteAsync(null);
            IProgress<VerificationProgress>? progress = await harness.DuplicateAudit.Entered.WaitAsync(_stateTimeout);
            Assert.NotNull(progress);

            vm.RequestPauseResumeCommand.Execute(null);
            progress.Report(AuditProgress(totalFiles: 0, isPaused: true));
            await WaitUntilAsync(() => vm.Run.Display.IsPaused);

            // Queued before the pause.
            progress.Report(AuditProgress(totalFiles: 4, isPaused: false));
            await WaitUntilAsync(() => vm.Run.Display.Status == "0 of 4 files compared. Press Resume to continue.");

            Assert.True(vm.Run.Display.IsPaused);
            Assert.True(vm.Run.Display.CanPauseOrResume);
            Assert.Equal(RESUME_BUTTON_TEXT, vm.Run.Display.PauseButtonText);
            Assert.Equal(DUPLICATE_SCAN_PAUSED, vm.Run.Display.Headline);

            // Queued before the resume.
            progress.Report(AuditProgress(totalFiles: 0, isPaused: true));
            vm.RequestPauseResumeCommand.Execute(null);
            Assert.Equal("Comparing 0 of 4 files", vm.Run.Display.Headline);
            await WaitUntilAsync(() => vm.Run.Display.Headline != "Comparing 0 of 4 files");

            Assert.False(vm.Run.Display.IsPaused);
            Assert.True(vm.Run.Display.CanPauseOrResume);
            Assert.Equal(PAUSE_BUTTON_TEXT, vm.Run.Display.PauseButtonText);
            Assert.Equal("Looking for duplicates", vm.Run.Display.Headline);

            harness.DuplicateAudit.Gate.Open();
            await audit.WaitAsync(_completionTimeout);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, DUPLICATE_SCAN_COMPLETE);
        });
    }

    [Fact]
    public void PartiallyBackedUpVerdict_OffersCopyThatCompletesTheSecondDestination()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            string[] photos = { "IMG_0001.JPG", "IMG_0002.JPG", "IMG_0003.JPG" };
            foreach (string photo in photos)
            {
                harness.WriteBackedUpPhoto(photo);
            }

            string secondBackup = harness.CreateDirectory("ssd2");
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            vm.Setup.AddDestination(secondBackup);

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Partial, vm.Verdict.Kind);
            Assert.True(vm.HasUnprotectedFiles);
            Assert.Equal("Copy 3 files", vm.CopyButtonText);
            Assert.True(vm.CanStartCopy);
            Assert.True(vm.CopyMissingCommand.CanExecute(null));

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal(photos.Length, vm.LastVerificationSummary?.FullyVerifiedFiles);
            foreach (string photo in photos)
            {
                Assert.True(File.Exists(Path.Combine(secondBackup, photo)));
            }

            Assert.False(vm.HasUnprotectedFiles);
            Assert.False(vm.CanStartCopy);
        });
    }

    // The copy must never overwrite the mismatching backup. That guarantee belongs to MediaCopier and is tested
    // there; this test only checks that the remediation is offered.
    [Fact]
    public void CorruptBackupVerdict_OffersCopy()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            harness.WriteBackedUpPhoto("IMG_0002.JPG");
            harness.WriteBackedUpPhoto("IMG_0003.JPG");
            string corruptBackup = Path.Combine(harness.BackupDir, "IMG_0003.JPG");
            byte[] corruptContent = File.ReadAllBytes(corruptBackup);
            corruptContent[0] ^= 0xFF;
            File.WriteAllBytes(corruptBackup, corruptContent);

            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            Assert.Equal(1, vm.CorruptCount);
            Assert.Equal(0, vm.MissingCount);
            Assert.True(vm.HasUnprotectedFiles);
            Assert.Equal("Copy 1 file", vm.CopyButtonText);
            Assert.True(vm.CanStartCopy);
            Assert.True(vm.CopyMissingCommand.CanExecute(null));
        });
    }

    private static VerificationProgress AuditProgress(int totalFiles, bool isPaused) => new(
        CurrentFile: string.Empty,
        ProcessedFiles: 0,
        TotalFiles: totalFiles,
        ProcessedBytes: 0,
        TotalBytes: 0,
        Phase: string.Empty,
        IsPaused: isPaused);

    private static void StageCardWithMissingPhotos(VerdictTestHarness harness)
    {
        harness.WriteBackedUpPhoto(BACKED_UP_PHOTO);
        foreach (string photo in _missingPhotos)
        {
            harness.WritePhoto(harness.CardDir, photo);
        }

        harness.ViewModel.Setup.SourcePath = harness.CardDir;
        harness.ViewModel.Setup.AddDestination(harness.BackupDir);
    }

    private static async Task VerifyCardWithMissingPhotosAsync(VerdictTestHarness harness)
    {
        StageCardWithMissingPhotos(harness);

        await harness.ViewModel.VerifyCommand.ExecuteAsync(null);

        Assert.Equal(SafetyVerdictKind.Unsafe, harness.ViewModel.Verdict.Kind);
        Assert.True(harness.ViewModel.CanStartCopy);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > _stateTimeout)
            {
                Assert.Fail($"Condition not reached within {_stateTimeout.TotalSeconds:F0}s");
            }

            await Task.Delay(POLL_INTERVAL_MS);
        }
    }
}
