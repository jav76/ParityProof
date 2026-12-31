using System;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class ClosingTests : MainWindowTest
{
    private bool _isClosed;

    [AvaloniaFact]
    public void ClosingWhenNothingRuns_ClosesAtOnce()
    {
        MainWindowHarness app = OpenAndWatchForClose();

        app.Window.Close();

        Assert.True(_isClosed);
    }

    [AvaloniaFact]
    public async Task ClosingDuringAnOperation_AsksFirst()
    {
        MainWindowHarness app = await CloseWhileVerifyingAsync();

        Assert.False(_isClosed);
        Assert.True(app.ViewModel.ShowCancelConfirmation);
        Assert.True(app.ViewModel.IsOperationActive);
        Assert.False(app.ViewModel.IsCancelling);
    }

    [AvaloniaFact]
    public async Task ConfirmingTheCancel_StopsTheOperationAndThenCloses()
    {
        MainWindowHarness app = await CloseWhileVerifyingAsync();

        app.Click("Yes, Cancel");
        await app.WaitUntilOperationEndsAsync();

        Assert.True(_isClosed);
        Assert.Equal("Verification cancelled by user.", app.ViewModel.Notice?.Message);
    }

    [AvaloniaFact]
    public async Task DismissingTheQuestion_KeepsTheAppOpenEvenAfterALaterCancel()
    {
        MainWindowHarness app = await CloseWhileVerifyingAsync();

        app.Click("Keep Running");

        Assert.False(_isClosed);
        Assert.False(app.ViewModel.ShowCancelConfirmation);
        Assert.True(app.ViewModel.IsOperationActive);

        app.ViewModel.RequestCancelCommand.Execute(null);
        app.Settle();
        app.Click("Yes, Cancel");
        await app.WaitUntilOperationEndsAsync();

        Assert.False(_isClosed);
    }

    [AvaloniaFact]
    public async Task FinishingWhileTheQuestionIsOpen_Closes()
    {
        MainWindowHarness app = await CloseWhileVerifyingAsync();

        app.Engine.Finish();
        await app.WaitUntilOperationEndsAsync();

        Assert.True(_isClosed);
        Assert.False(app.ViewModel.ShowCancelConfirmation);
    }

    // The window must not close between the copy and its verification: nothing has checked the new files yet.
    [AvaloniaFact]
    public async Task CopyFinishingWhileTheQuestionIsOpen_ClosesOnlyAfterItsVerification()
    {
        MainWindowHarness app = OpenAndWatchForClose();
        Task copy = await app.StartCopyingAsync();
        app.Window.Close();
        Assert.True(app.ViewModel.ShowCancelConfirmation);

        while (!app.ViewModel.Run.Display.Headline.StartsWith("Checking", StringComparison.Ordinal))
        {
            Assert.False(copy.IsCompleted);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        app.Settle();
        Assert.False(_isClosed);
        Assert.True(app.ViewModel.ShowCancelConfirmation);

        app.Engine.Finish();
        await copy;
        app.Settle();

        Assert.True(_isClosed);
    }

    private async Task<MainWindowHarness> CloseWhileVerifyingAsync()
    {
        MainWindowHarness app = OpenAndWatchForClose();
        await app.StartVerifyingAsync();
        app.Window.Close();
        app.Settle();
        return app;
    }

    private MainWindowHarness OpenAndWatchForClose()
    {
        MainWindowHarness app = Open(width: 1280, height: 800, backupCount: 1);
        app.Window.Closed += (_, _) => _isClosed = true;
        return app;
    }
}
