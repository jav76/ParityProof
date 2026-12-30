using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class SafetyBannerContrastTests
{
    // WCAG 2.2 AA for normal-size text; the banner's second line is 13 px.
    private const double MINIMUM_CONTRAST = 4.5;

    [Fact]
    public void WhiteBannerText_IsReadableInEveryState()
    {
        UiThreadSimulator.Run(async () =>
        {
            Dictionary<string, string> colorByState = new(StringComparer.Ordinal);
            await VisitEveryBannerStateAsync(colorByState);

            string[] unreadable = colorByState
                .Where(state => ContrastWithWhite(state.Value) < MINIMUM_CONTRAST)
                .Select(state => $"{state.Key}: {state.Value} is {ContrastWithWhite(state.Value):F2}:1")
                .ToArray();
            Assert.Empty(unreadable);

            Assert.Equal("Safe", Assert.Single(colorByState, state => state.Value == VerdictTestHarness.COLOR_SAFE).Key);
            Assert.Equal(
                "Unsafe",
                Assert.Single(colorByState, state => state.Value == VerdictTestHarness.COLOR_UNSAFE).Key);
            Assert.Equal(VerdictTestHarness.COLOR_ATTENTION, colorByState["Partial"]);
            Assert.NotEqual(colorByState["NotChecked"], colorByState["NoMedia"]);
        });
    }

    [Theory]
    [InlineData("#000000", 21.0)]
    [InlineData("#FFFFFF", 1.0)]
    [InlineData("#767676", 4.54)]
    public void ContrastWithWhite_MatchesPublishedValues(string color, double expected)
    {
        Assert.Equal(expected, ContrastWithWhite(color), precision: 2);
    }

    private static async Task VisitEveryBannerStateAsync(Dictionary<string, string> colorByState)
    {
        string[] expectedStates =
        {
            "NotChecked", "InputsChanged", "Safe", "Partial", "Unsafe", "NoMedia", "Cancelling...",
            "Verification in progress", "Verification paused", "Duplicate scan in progress",
            "Duplicate scan paused", "Backup copy in progress", "Backup copy paused"
        };

        using (VerdictTestHarness harness = new())
        {
            MainViewModel vm = harness.ViewModel;
            Record(vm, colorByState);
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);

            harness.WritePhoto(harness.CardDir, "IMG_0001.JPG");
            await PauseThenCancelAsync(
                vm,
                "Verification",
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
                "Backup copy",
                harness.VerifyCardWithNewPhotoAsync,
                () => vm.CopyMissingCommand.ExecuteAsync(null));
            await vm.VerifyCommand.ExecuteAsync(null);
            await vm.CopyMissingCommand.ExecuteAsync(null);
            vm.AddDestination(harness.CreateDirectory("nas"));
            await vm.VerifyCommand.ExecuteAsync(null);
        }

        Assert.Empty(expectedStates.Except(colorByState.Keys));
    }

    private static void Record(MainViewModel vm, Dictionary<string, string> colorByState)
    {
        void RecordState() =>
            colorByState[vm.IsOperationActive ? vm.OperationHeadline : vm.Verdict.Kind.ToString()] = vm.BannerColor;

        RecordState();

        // An operation state assigns its headline, then its color, then its status text. The text event covers states
        // that share a color with the previous one, which raise no color event.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.BannerColor) or nameof(MainViewModel.OperationStatusText))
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

    private static double ContrastWithWhite(string color)
    {
        double luminance =
            (0.2126 * Channel(color, 1)) + (0.7152 * Channel(color, 3)) + (0.0722 * Channel(color, 5));
        return 1.05 / (luminance + 0.05);
    }

    private static double Channel(string color, int start)
    {
        double value = int.Parse(color.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
