using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Problems with the card and the backups are shown next to their field, and nowhere else.
/// </summary>
public sealed class SetupProblemTests : MainWindowTest
{
    private const string NOT_FOUND = "This folder was not found.";

    [AvaloniaTheory]
    [InlineData(960, 650, 1, "1.00")]
    [InlineData(960, 650, 5, "1.00")]
    [InlineData(960, 650, 2, "1.50")]
    [InlineData(1440, 900, 5, "1.00")]
    public async Task AMissingCard_IsShownBelowItsFieldWhichGetsTheFocus(double width, double height, int backupCount, string scale)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        app.ViewModel.Setup.SourcePath = app.CardDir + "2";
        app.WaitForCard();

        await StartWithKeyboardAsync(app);

        TextBox field = app.Find<TextBox>("Source Media Storage Path");
        AssertShownBelow(app, field, NOT_FOUND);
        Assert.Same(field, app.Window.FocusManager.GetFocusedElement());

        app.ViewModel.Setup.SourcePath = app.CardDir;
        app.Settle();
        AssertNotShown(app, field, NOT_FOUND);
        Assert.Same(field, app.Window.FocusManager.GetFocusedElement());
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public async Task AMissingBackup_IsShownBelowTheAddButtonWhichGetsTheFocus(double width, double height)
    {
        const string PROBLEM = "Add at least one backup first.";
        MainWindowHarness app = Open(width, height, backupCount: 0);
        app.WaitForCard();

        await StartWithKeyboardAsync(app);

        Button add = app.Find<Button>("Add Backup Destination Folder");
        AssertShownBelow(app, add, PROBLEM);
        Assert.Same(add, app.Window.FocusManager.GetFocusedElement());

        app.FolderPicker.Answer = app.CreateDirectory("Archive");
        Press(app, PhysicalKey.Enter);
        app.WaitForBackups();
        AssertNotShown(app, add, PROBLEM);
        Assert.Equal("Archive", Assert.Single(app.ViewModel.Setup.Destinations).Name);
        Assert.Same(add, app.Window.FocusManager.GetFocusedElement());
    }

    // The last of five backups is below the visible part of the setup in a small window.
    [AvaloniaTheory]
    [InlineData(960, 650, "1.00")]
    [InlineData(960, 650, "1.10")]
    [InlineData(960, 650, "1.50")]
    [InlineData(1440, 900, "1.00")]
    public async Task ABackupOnTheCard_IsShownInItsRowWhichGetsTheFocus(double width, double height, string scale)
    {
        const string PROBLEM = "This folder is on the card. Choose a folder on another drive.";
        MainWindowHarness app = Open(width, height, backupCount: 5);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        BackupDestinationViewModel backup = app.ViewModel.Setup.Destinations[4];
        backup.RootPath = app.CreateDirectory("EOS_DIGITAL/DCIM");
        app.WaitForBackups();

        await StartWithKeyboardAsync(app);

        CheckBox use = app.Find<CheckBox>("Use Backup 5");
        AssertShownBelow(app, use, PROBLEM);
        Assert.Same(use, app.Window.FocusManager.GetFocusedElement());
        Assert.Same(backup, FindTexts(app, PROBLEM).Single().FindAncestorOfType<BackupCard>()?.DataContext);

        Press(app, PhysicalKey.Space);
        AssertNotShown(app, use, PROBLEM);
        Assert.False(app.ViewModel.HasResults);
    }

    // This one is only found while the operation has already started, and every field is disabled until it ends.
    [AvaloniaFact]
    public async Task ABackupThatIsBlocked_GetsTheFocusWhenTheOperationHasEnded()
    {
        Assert.SkipUnless(System.OperatingSystem.IsLinux(), "Only Flatpak has a document portal.");
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        BackupDestinationViewModel backup = app.ViewModel.Setup.Destinations[1];
        backup.RootPath = "/run/user/1000/doc/1a2b3c4d/Photos";
        app.WaitForBackups();

        await StartWithKeyboardAsync(app);

        CheckBox use = app.Find<CheckBox>("Use Backup 2");
        AssertShownBelow(app, use, backup.BlockedReason);
        Assert.Same(use, app.Window.FocusManager.GetFocusedElement());
        Assert.False(app.ViewModel.HasNotice);
    }

    [AvaloniaFact]
    public void ARejectedFolder_IsExplainedBelowTheAddButton()
    {
        const string PROBLEM = "This folder is already one of your backups.";
        MainWindowHarness app = Open(960, 650, backupCount: 2);
        app.FolderPicker.Answer = app.ViewModel.Setup.Destinations[0].RootPath;
        Button add = app.Find<Button>("Add Backup Destination Folder");
        add.Focus(NavigationMethod.Tab);

        Press(app, PhysicalKey.Enter);

        AssertShownBelow(app, add, PROBLEM);
        Assert.Equal(["Select Backup Destination Folder"], app.FolderPicker.Titles);
        Assert.Equal(2, app.ViewModel.Setup.Destinations.Count);
    }

    [AvaloniaFact]
    public void Browse_ChoosesTheCard()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.FolderPicker.Answer = app.CreateDirectory("CARD_B");

        app.Click("Browse");

        Assert.Equal(app.FolderPicker.Answer, app.ViewModel.Setup.SourcePath);
        Assert.Equal(app.FolderPicker.Answer, app.Find<TextBox>("Source Media Storage Path").Text);
        Assert.Equal(["Select Source Media (SD Card or Folder)"], app.FolderPicker.Titles);
    }

    private static async Task StartWithKeyboardAsync(MainWindowHarness app)
    {
        app.Find<Button>("Check ").Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.Enter);
        await app.WaitUntilOperationEndsAsync();
    }

    private static void AssertShownBelow(MainWindowHarness app, Control field, string problem)
    {
        TextBlock text = Assert.Single(FindTexts(app, problem));
        app.AssertFullyVisible(text);
        double distance = app.BoundsInWindow(text).Top - app.BoundsInWindow(field).Bottom;
        Assert.InRange(distance, 0, 40);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(text));
        Assert.Equal(problem, ControlAutomationPeer.CreatePeerForElement(field).GetHelpText());
        Assert.False(app.ViewModel.HasNotice);
    }

    private static void AssertNotShown(MainWindowHarness app, Control field, string problem)
    {
        Assert.Empty(FindTexts(app, problem));
        Assert.NotEqual(problem, ControlAutomationPeer.CreatePeerForElement(field).GetHelpText());
    }

    private static TextBlock[] FindTexts(MainWindowHarness app, string text) => app.Window.GetVisualDescendants().OfType<TextBlock>()
        .Where(block => block.IsEffectivelyVisible && block.Text == text).ToArray();

    private static void Press(MainWindowHarness app, PhysicalKey key)
    {
        app.Window.KeyPressQwerty(key, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        app.Settle();
    }
}
