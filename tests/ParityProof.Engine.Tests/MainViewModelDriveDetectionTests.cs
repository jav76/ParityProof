using System;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelDriveDetectionTests
{
    [Fact]
    public void ViewModel_ListensForDrivesButLeavesTheDetectorToItsOwner()
    {
        bool isDisposed = false;
        ScriptedDriveDetector drives = new()
        {
            OnDispose = () => isDisposed = true
        };

        MainViewModel vm = TestViewModel.Create(driveDetector: drives);

        Assert.True(drives.HasListeners);
        Assert.False(drives.IsStarted);

        vm.Dispose();

        Assert.False(drives.HasListeners);
        Assert.False(isDisposed);
    }

    [Fact]
    public void DriveEvent_IsAppliedOnTheThreadThatCreatedTheViewModel()
    {
        using VerdictTestHarness harness = new();
        MainViewModel vm = harness.ViewModel;
        int? threadId = null;
        vm.Setup.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SetupViewModel.SourcePath))
            {
                threadId = Environment.CurrentManagedThreadId;
            }
        };

        harness.ChangeDrive(harness.CardDir, DriveEventType.Inserted);

        Assert.Equal(harness.CardDir, vm.Setup.SourcePath);
        Assert.Equal(Environment.CurrentManagedThreadId, threadId);
    }
}
