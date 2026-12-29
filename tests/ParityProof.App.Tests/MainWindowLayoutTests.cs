using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace ParityProof.App.Tests;

public sealed class MainWindowLayoutTests : MainWindowTest
{
    [AvaloniaFact]
    public void VerifyButton_IsFullyVisible()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 0);

        app.AssertFullyVisible(app.Find<Button>("Verify Backups"));
    }
}
