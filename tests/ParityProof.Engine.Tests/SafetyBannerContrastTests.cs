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
            "READY FOR VERIFICATION", "VERIFICATION IN PROGRESS", "VERIFICATION PAUSED", "CANCELLING",
            "VERIFICATION CANCELLED", "VERIFICATION FAILED", "SAFE TO FORMAT", "PARTIALLY BACKED UP",
            "UNSAFE TO FORMAT", "NO MEDIA DETECTED", "INPUTS CHANGED", "DUPLICATE AUDIT IN PROGRESS",
            "DUPLICATE AUDIT PAUSED", "DUPLICATE AUDIT COMPLETE", "DUPLICATE AUDIT CANCELLED",
            "DUPLICATE AUDIT FAILED", "BACKUP COPY IN PROGRESS", "BACKUP COPY PAUSED", "BACKUP COPY CANCELLED"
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
                "VERIFICATION",
                () => Task.CompletedTask,
                () => vm.VerifyCommand.ExecuteAsync(null));
            await FailAsync(harness.Engine.Gate, vm.VerifyCommand.ExecuteAsync);
            await PauseThenCancelAsync(
                vm,
                "DUPLICATE AUDIT",
                () => Task.CompletedTask,
                () => vm.ScanDuplicatesCommand.ExecuteAsync(null));
            await FailAsync(harness.DuplicateAudit.Gate, vm.ScanDuplicatesCommand.ExecuteAsync);
            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            await PauseThenCancelAsync(
                vm,
                "BACKUP COPY",
                harness.VerifyCardWithNewPhotoAsync,
                () => vm.CopyMissingCommand.ExecuteAsync(null));
            await vm.VerifyCommand.ExecuteAsync(null);
            await vm.CopyMissingCommand.ExecuteAsync(null);
            vm.AddDestination(harness.CreateDirectory("nas"));
            await vm.VerifyCommand.ExecuteAsync(null);
        }

        string[] unvisited = expectedStates
            .Where(state => !colorByState.Keys.Any(text => text.StartsWith(state, StringComparison.Ordinal)))
            .ToArray();
        Assert.Empty(unvisited);
    }

    private static void Record(MainViewModel vm, Dictionary<string, string> colorByState)
    {
        colorByState[vm.SafetyBadgeText] = vm.SafetyBadgeColor;

        // Every state assigns its text, then its color, then usually the status message. The message event covers
        // states that share a color with the previous one, which raise no color event.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.SafetyBadgeColor) or nameof(MainViewModel.StatusMessage))
            {
                colorByState[vm.SafetyBadgeText] = vm.SafetyBadgeColor;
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
            Task run = await OperationPauser.StartAndPauseAsync(vm, $"{operation} PAUSED", prepareAsync, startAsync);
            vm.ConfirmCancelCommand.Execute(null);
            await run;
            if (vm.SafetyBadgeText == $"{operation} CANCELLED")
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
