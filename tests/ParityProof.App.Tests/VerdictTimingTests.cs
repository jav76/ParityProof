using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class VerdictTimingTests : MainWindowTest
{
    // Between the verdict and the end of the run, a changed input would clear the results but leave "safe" on screen.
    // Avalonia switches synchronization contexts by priority, which could open such a gap.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShowingTheVerdictAndEndingTheOperation_LeaveNoGapForOtherInput(bool startsFromInputPriority)
    {
        MainWindowHarness app = Open(width: 1280, height: 800, backupCount: 1);
        MainViewModel vm = app.ViewModel;
        app.Engine.Files = [MediaStatus.Verified];
        bool? wasActiveInTheNextJob = null;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.HasResults) && vm.HasResults)
            {
                Dispatcher.UIThread.Post(() => wasActiveInTheNextJob = vm.IsOperationActive, DispatcherPriority.Send);
            }
        };

        DispatcherPriority priority = startsFromInputPriority ? DispatcherPriority.Input : DispatcherPriority.Normal;
        await Dispatcher.UIThread.InvokeAsync(() => vm.VerifyCommand.ExecuteAsync(null), priority);
        app.Settle();

        Assert.StartsWith("SAFE TO FORMAT", vm.SafetyBadgeText);
        Assert.False(wasActiveInTheNextJob);
    }
}
