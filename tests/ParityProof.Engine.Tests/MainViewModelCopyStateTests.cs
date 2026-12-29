using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelCopyStateTests
{
    private const string PARTIAL_BADGE_PREFIX = "PARTIALLY BACKED UP";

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

            Assert.Equal("BACKUP COPY CANCELLED", vm.SafetyBadgeText);
            AssertCopyEndedWithoutVerification(harness);

            harness.Copier.Gate.Open();
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.StartsWith(VerdictTestHarness.SAFE_BADGE_PREFIX, vm.SafetyBadgeText);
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

            Assert.Equal("BACKUP COPY FAILED", vm.SafetyBadgeText);
            Assert.Contains("Drive went offline", vm.StatusMessage);
            AssertCopyEndedWithoutVerification(harness);

            harness.Copier.Gate.FailureToThrow = null;
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.StartsWith(VerdictTestHarness.SAFE_BADGE_PREFIX, vm.SafetyBadgeText);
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
            vm.AddDestination(secondBackup);
            await VerifyCardWithMissingPhotosAsync(harness);

            harness.Copier.UnwritableDestination = secondBackup;
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(2, harness.Engine.RunCount);
            Assert.StartsWith(PARTIAL_BADGE_PREFIX, vm.SafetyBadgeText);
            Assert.Equal(_missingPhotos.Length, vm.PartialCount);
            Assert.True(vm.CanStartCopy);
            Assert.Contains("3 of 3 files not copied to 'usb-stick'", vm.StatusMessage);
            foreach (string photo in _missingPhotos)
            {
                Assert.True(File.Exists(Path.Combine(harness.BackupDir, photo)));
                Assert.False(File.Exists(Path.Combine(secondBackup, photo)));
            }
        });
    }

    [Fact(Skip = "Known failure: the verification starts anyway. Fixed by #45.")]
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

            Assert.Equal("BACKUP COPY CANCELLED", vm.SafetyBadgeText);
            AssertCopyEndedWithoutVerification(harness);
        });
    }

    [Fact(Skip = "Known failure: the pause is lost and the verification runs. Fixed by #45.")]
    public void PausingAsTheCopyFinishes_PausesTheVerification()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = await VerifyCardWithMissingPhotosAsync();
            MainViewModel vm = harness.ViewModel;

            harness.Copier.FinishGate.Close();
            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            await harness.Copier.Finishing.WaitAsync(_timeout);
            vm.RequestPauseResumeCommand.Execute(null);
            harness.Copier.FinishGate.Open();
            await WaitUntilAsync(() => vm.IsPaused || copy.IsCompleted);

            Assert.True(vm.IsPaused);
            Assert.False(copy.IsCompleted);

            vm.RequestPauseResumeCommand.Execute(null);
            await copy.WaitAsync(_timeout);

            Assert.StartsWith(VerdictTestHarness.SAFE_BADGE_PREFIX, vm.SafetyBadgeText);
        });
    }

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

        harness.ViewModel.SourcePath = harness.CardDir;
        harness.ViewModel.AddDestination(harness.BackupDir);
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
