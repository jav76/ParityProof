using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class DuplicateScanWindowTests : MainWindowTest
{
    private bool _isClosed;

    [AvaloniaFact]
    public async Task ConfirmingTheCancel_StopsTheScanAndThenCloses()
    {
        MainWindowHarness app = await CloseWhileScanningAsync();
        Assert.False(_isClosed);
        Assert.True(app.ViewModel.ShowCancelConfirmation);

        app.Click("Yes, Cancel");
        await app.WaitUntilOperationEndsAsync();

        Assert.True(_isClosed);
        Assert.Equal("Duplicate scan cancelled by user.", app.ViewModel.Notice?.Message);
    }

    [AvaloniaFact]
    public async Task FinishingWhileTheQuestionIsOpen_Closes()
    {
        MainWindowHarness app = await CloseWhileScanningAsync();

        app.DuplicateAnalyzer.Finish();
        await app.WaitUntilOperationEndsAsync();

        Assert.True(_isClosed);
        Assert.False(app.ViewModel.ShowCancelConfirmation);
    }

    // As for a verification: a changed input between the results and the end would clear one but not the other.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShowingTheResultsAndEndingTheScan_LeaveNoGapForOtherInput(bool startsFromInputPriority)
    {
        MainWindowHarness app = Open(width: 1280, height: 800, backupCount: 1);
        MainViewModel vm = app.ViewModel;
        app.WriteCardPhoto();
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        bool? wasActiveInTheNextJob = null;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsDuplicatesTabActive))
            {
                Dispatcher.UIThread.Post(() => wasActiveInTheNextJob = vm.IsOperationActive, DispatcherPriority.Send);
            }
        };

        DispatcherPriority priority = startsFromInputPriority ? DispatcherPriority.Input : DispatcherPriority.Normal;
        await Dispatcher.UIThread.InvokeAsync(() => vm.ScanDuplicatesCommand.ExecuteAsync(null), priority);
        app.Settle();

        Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        Assert.False(wasActiveInTheNextJob);
    }

    private async Task<MainWindowHarness> CloseWhileScanningAsync()
    {
        MainWindowHarness app = Open(width: 1280, height: 800, backupCount: 1);
        app.Window.Closed += (_, _) => _isClosed = true;
        await app.StartScanningDuplicatesAsync();
        app.Window.Close();
        app.Settle();
        return app;
    }
}
