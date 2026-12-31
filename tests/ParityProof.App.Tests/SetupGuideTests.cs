using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// What the place of the file list says while there are no files.
/// </summary>
public sealed class SetupGuideTests : MainWindowTest
{
    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public async Task FirstRun_SaysWhatToDoNextAndTicksOffWhatIsDone(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 0);
        app.ViewModel.Setup.SourcePath = string.Empty;
        app.WaitForCard();
        string[] nothingDone =
        [
            "1", "Choose the card", "Insert it, or browse to its folder.",
            "2", "Add your backups", "Choose the folder on each drive that should hold the same files.",
            "3", "Check the backups", "Press Check backups. This only reads: nothing changes on the card or the backups.",
            "Your files are listed here after the first check."
        ];
        AssertShown(app, nothingDone);
        Assert.Equal(0, CountTicks(app));

        app.ViewModel.Setup.SourcePath = app.CardDir;
        app.WaitForCard();
        AssertShown(app, ["Choose the card", app.CardDir, .. nothingDone[3..]]);
        Assert.Equal(1, CountTicks(app));

        app.ViewModel.Setup.AddDestination(app.CreateDirectory("Archive"));
        app.Settle();
        AssertShown(app, ["Choose the card", app.CardDir, "Add your backups", "Archive", .. nothingDone[6..]]);
        Assert.Equal(2, CountTicks(app));

        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        Assert.False(FindArea(app).IsEffectivelyVisible);
        Assert.True(app.Find<TextBox>("Search Media Files").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void ACardFolderThatIsNotThere_IsNotTickedOffUntilItIs()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 0);
        string card = app.CardDir + "2";

        app.ViewModel.Setup.SourcePath = card;
        app.WaitForCard();
        Assert.Equal(new SetupStep(1, "Choose the card", "This folder was not found.", IsDone: false), app.ViewModel.Setup.SetupSteps[0]);
        Assert.Equal(0, CountTicks(app));

        app.CreateDirectory("EOS_DIGITAL2");
        app.ViewModel.Setup.RefreshBackups();
        app.WaitForCard();
        Assert.Equal(new SetupStep(1, "Choose the card", card, IsDone: true), app.ViewModel.Setup.SetupSteps[0]);
        Assert.Equal(1, CountTicks(app));

        Directory.Delete(card);
        app.Drives.Raise("/media/other-drive", DriveEventType.Removed);
        app.Settle();
        app.WaitForCard();
        Assert.Equal(0, CountTicks(app));
    }

    // No drive event comes for a network share, or when another card is there before the drives are listed again.
    [AvaloniaFact]
    public async Task ACheckedCardThatIsGone_TakesTheVerdictAwayAndDoesNotBringItBack()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        ActivateWindow(app);
        Assert.Equal(SafetyVerdictKind.Safe, app.ViewModel.Verdict.Kind);

        Directory.Delete(app.CardDir);
        ActivateWindow(app);
        Assert.Equal("Check this card again before you format it", app.ViewModel.Verdict.Headline);
        Assert.Equal("The card was disconnected, so the last result no longer applies.", app.ViewModel.Verdict.Explanation);
        Assert.False(app.ViewModel.HasResults);

        app.CreateDirectory("EOS_DIGITAL");
        app.WriteCardPhoto();
        ActivateWindow(app);
        Assert.True(app.ViewModel.Setup.SetupSteps[0].IsDone);
        Assert.Equal(SafetyVerdictKind.InputsChanged, app.ViewModel.Verdict.Kind);
    }

    // A slow folder must not look chosen because the one before it was there.
    [AvaloniaFact]
    public void AnotherCardFolder_IsNotTickedOffBeforeItWasLookedAt()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 0);
        app.WaitForCard();
        Assert.Equal(1, CountTicks(app));

        app.ViewModel.Setup.SourcePath = app.CardDir + "2";

        Assert.Equal(new SetupStep(1, "Choose the card", app.CardDir + "2", IsDone: false), app.ViewModel.Setup.SetupSteps[0]);
    }

    [AvaloniaFact]
    public async Task LaterStates_SayWhyNoFilesAreListed()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
        app.Settle();
        AssertShown(app, "Your files are listed here after the next check.");
        Assert.False(app.Find<TextBox>("Search Media Files").IsEffectivelyVisible);

        app.Engine.Files = [];
        app.Engine.SafetyStatus = OverallSafetyStatus.NoMediaFound;
        await app.VerifyAsync();
        AssertShown(app, "There are no files to list.");

        await app.StartVerifyingAsync();
        AssertShown(app, "Problems are listed here as soon as they are found. All files are listed after the check.");
    }

    // Like coming back from the file manager.
    private static void ActivateWindow(MainWindowHarness app)
    {
        app.Window.Activate();
        app.Settle();
        app.WaitForCard();
        app.WaitForBackups();
    }

    private static void AssertShown(MainWindowHarness app, params string[] expected)
    {
        TextBlock[] texts = FindArea(app).GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).ToArray();
        Assert.Equal(expected, texts.Select(text => text.Text));
        Assert.All(texts, app.AssertFullyVisible);
    }

    private static int CountTicks(MainWindowHarness app) =>
        FindArea(app).GetVisualDescendants().OfType<Icon>().Count(icon => icon.IsEffectivelyVisible);

    private static ScrollViewer FindArea(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(area => area.Name == "EmptyFileList");
}
