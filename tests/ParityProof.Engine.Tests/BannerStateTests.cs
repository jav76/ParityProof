using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class BannerStateTests
{
    // No kind means that an operation runs, so the window hides the verdict.
    private static readonly HashSet<(string Headline, SafetyVerdictKind? Kind)> _expectedStates =
    [
        ("Not checked yet", SafetyVerdictKind.NotChecked),
        ("Check this card again before you format it", SafetyVerdictKind.InputsChanged),
        ("This card is safe to format", SafetyVerdictKind.Safe),
        ("Not every file on this card was checked", SafetyVerdictKind.NotFullyChecked),
        ("Some backups are missing files", SafetyVerdictKind.Partial),
        ("Do not format this card", SafetyVerdictKind.Unsafe),
        ("No photos or videos found", SafetyVerdictKind.NoMedia),
        ("Looking for files", null),
        ("Checking # of # files", null),
        ("Check paused", null),
        ("Cancelling the check", null),
        ("Looking for duplicates", null),
        ("Duplicate scan paused", null),
        ("Cancelling the duplicate scan", null),
        ("Getting ready to copy", null),
        ("Copying # of # files", null),
        ("Copy paused", null),
        ("Cancelling the copy", null)
    ];

    [Fact]
    public void EveryState_HasAHeadlineOfItsOwn()
    {
        UiThreadSimulator.Run(async () =>
        {
            HashSet<(string Headline, SafetyVerdictKind? Kind)> states = [];
            await VisitEveryBannerStateAsync(states);

            Assert.Empty(_expectedStates.Except(states));
            Assert.Empty(states.Except(_expectedStates));
        });
    }

    private static async Task VisitEveryBannerStateAsync(HashSet<(string Headline, SafetyVerdictKind? Kind)> states)
    {
        using (VerdictTestHarness harness = new())
        {
            MainViewModel vm = harness.ViewModel;
            Record(vm, states);
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);

            harness.WritePhoto(harness.CardDir, "IMG_0001.JPG");
            await PauseThenCancelAsync(
                vm,
                "Check",
                () => Task.CompletedTask,
                () => vm.VerifyCommand.ExecuteAsync(null));
            await FailAsync(harness.Engine.Gate, vm.VerifyCommand.ExecuteAsync);
            await PauseThenCancelAsync(
                vm,
                "Duplicate scan",
                () => Task.CompletedTask,
                () => vm.ScanDuplicatesCommand.ExecuteAsync(null));
            await FailAsync(harness.DuplicateAudit.Gate, vm.ScanDuplicatesCommand.ExecuteAsync);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            await PauseThenCancelAsync(
                vm,
                "Copy",
                harness.VerifyCardWithNewPhotoAsync,
                () => vm.CopyMissingCommand.ExecuteAsync(null));
            await vm.VerifyCommand.ExecuteAsync(null);
            await vm.CopyMissingCommand.ExecuteAsync(null);
            harness.WriteBackedUpPhoto("MVI_0002.MP4");
            await vm.VerifyCommand.ExecuteAsync(null);
            vm.Setup.AddDestination(harness.CreateDirectory("nas"));
            await vm.VerifyCommand.ExecuteAsync(null);
        }
    }

    private static void Record(MainViewModel vm, HashSet<(string Headline, SafetyVerdictKind? Kind)> states)
    {
        void RecordState()
        {
            if (!vm.IsOperationActive)
            {
                states.Add((vm.Verdict.Headline, vm.Verdict.Kind));
            }
            else if (vm.Run.Display != new RunDisplay())
            {
                // Nothing is left of the operation just before the verdict takes its place again.
                string headline = Regex.Replace(vm.Run.Display.Headline, @"\d+", "#");
                states.Add((Regex.Replace(headline, "file$", "files"), null));
            }
        }

        RecordState();

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.Verdict) or nameof(MainViewModel.IsOperationActive))
            {
                RecordState();
            }
        };

        vm.Run.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunViewModel.Display))
            {
                RecordState();
            }
        };
    }

    private static async Task PauseThenCancelAsync(
        MainViewModel vm,
        string operation,
        Func<Task> prepareAsync,
        Func<Task> startAsync)
    {
        // Cancelling resumes the operation first, so a short one can still finish instead of being cancelled.
        for (int attempt = 0; attempt < OperationPauser.MAX_ATTEMPTS; attempt++)
        {
            Task run = await OperationPauser.StartAndPauseAsync(vm, $"{operation} paused", prepareAsync, startAsync);
            vm.ConfirmCancelCommand.Execute(null);
            await run;
            if (vm.Notice?.Message.EndsWith("cancelled by user.", StringComparison.Ordinal) == true)
            {
                return;
            }
        }
    }

    private static async Task FailAsync(OperationGate gate, Func<object?, Task> start)
    {
        gate.FailureToThrow = new IOException("Drive went offline");
        await start(null);
        gate.FailureToThrow = null;
    }
}
