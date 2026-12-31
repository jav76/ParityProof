using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class BackupCardTests : MainWindowTest
{
    [AvaloniaFact]
    public void ABackupThatIsNotConnected_SaysSoUntilItIsBack()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        BackupDestinationViewModel backup = app.ViewModel.Setup.Destinations[1];
        Assert.False(FindMark(app, backup).IsEffectivelyVisible);
        app.AssertFullyVisible(FindSpace(app, backup));

        Directory.Delete(backup.RootPath);
        Activate(app);

        StatusMark mark = FindMark(app, backup);
        app.AssertFullyVisible(mark);
        Assert.Equal("Not connected", ControlAutomationPeer.CreatePeerForElement(mark).GetName());
        Assert.False(FindSpace(app, backup).IsEffectivelyVisible);
        Assert.False(FindMark(app, app.ViewModel.Setup.Destinations[0]).IsEffectivelyVisible);

        Directory.CreateDirectory(backup.RootPath);
        Activate(app);

        Assert.False(FindMark(app, backup).IsEffectivelyVisible);
        app.AssertFullyVisible(FindSpace(app, backup));
    }

    [AvaloniaFact]
    public void ADifferentDrive_IsUsedAfterAClick()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        BackupDestinationViewModel backup = app.ViewModel.Setup.Destinations[0];
        ChangeDrive(app, backup);
        Assert.Equal("Different drive", FindMark(app, backup).Label);

        app.Click("Use this drive");

        Assert.Equal(BackupAvailability.Connected, backup.Availability);
        Assert.Equal("SECOND", backup.VolumeId);
        Assert.False(FindMark(app, backup).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void ABackup_IsRenamedWithTheKeyboard()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        BackupDestinationViewModel backup = app.ViewModel.Setup.Destinations[1];
        app.Find<Button>("Rename Backup 2").Focus(NavigationMethod.Tab);

        Press(app, PhysicalKey.Enter);
        Assert.Equal("New name for Backup 2", GetFocusedName(app));
        app.Window.KeyTextInput("Studio NAS");
        Press(app, PhysicalKey.Enter);

        Assert.Equal("Studio NAS", backup.Name);
        Assert.Equal("Rename Studio NAS", GetFocusedName(app));
        app.AssertFullyVisible(FindCard(app, backup).GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == backup.RootPath));

        Press(app, PhysicalKey.Enter);
        app.Window.KeyTextInput("Another");
        Press(app, PhysicalKey.Escape);
        Assert.Equal("Studio NAS", backup.Name);
        Assert.Equal("Rename Studio NAS", GetFocusedName(app));

        Press(app, PhysicalKey.Enter);
        Press(app, PhysicalKey.Backspace);
        Press(app, PhysicalKey.Enter);
        Assert.Equal("Backup 2", backup.Name);
    }

    [AvaloniaFact]
    public void AFolderThatIsGone_IsNoticedWhenTheWindowIsActivated()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        Directory.Delete(app.ViewModel.Setup.Destinations[1].RootPath);

        app.Window.Activate();
        app.Settle();
        app.WaitForBackups();

        Assert.Equal(
            [BackupAvailability.Connected, BackupAvailability.NotConnected],
            app.ViewModel.Setup.Destinations.Select(backup => backup.Availability));
    }

    [AvaloniaTheory]
    [InlineData(960, 650, 5)]
    [InlineData(1440, 900, 2)]
    public async Task TheQuestion_IsAnsweredWithTheKeyboard(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = [MediaStatus.Verified];
        Directory.Delete(app.ViewModel.Setup.Destinations[0].RootPath);
        Button verify = app.Find<Button>("Check ");
        verify.Focus(NavigationMethod.Tab);

        Press(app, PhysicalKey.Enter);
        await app.WaitUntilOperationEndsAsync();

        string[] buttons = ["Try again", "Turn off for this run", "Cancel"];
        Assert.Equal(buttons, FindAnswers(app).Select(button => button.Content));
        Assert.All(FindAnswers(app), app.AssertFullyVisible);
        Assert.Same(FindAnswers(app)[0], app.Window.FocusManager.GetFocusedElement());
        Press(app, PhysicalKey.Escape);
        Assert.False(app.ViewModel.HasBackupQuestion);
        Assert.Same(verify, app.Window.FocusManager.GetFocusedElement());

        Press(app, PhysicalKey.Enter);
        await app.WaitUntilOperationEndsAsync();
        Press(app, PhysicalKey.Tab);
        Press(app, PhysicalKey.Enter);
        await app.WaitUntilOperationEndsAsync();

        Assert.Equal("Not every backup was checked", app.ViewModel.Verdict.Headline);
        Assert.Equal(backupCount - 1, app.ViewModel.CheckedBackups.Count);
    }

    [AvaloniaTheory]
    [InlineData(960, 650, "1.00", false)]
    [InlineData(960, 650, "1.00", true)]
    [InlineData(960, 650, "1.25", false)]
    [InlineData(960, 650, "1.25", true)]
    [InlineData(960, 650, "1.50", false)]
    [InlineData(960, 650, "1.50", true)]
    [InlineData(1440, 900, "1.00", true)]
    public async Task TheQuestion_CanBeReadAndAnsweredWithLargeText(double width, double height, string scale, bool isDifferentDrive)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        BackupDestinationViewModel backup = app.ViewModel.Setup.Destinations[1];
        if (isDifferentDrive)
        {
            ChangeDrive(app, backup);
        }
        else
        {
            Directory.Delete(backup.RootPath);
        }

        await app.VerifyAsync();

        BackupQuestionView question = app.Window.GetVisualDescendants().OfType<BackupQuestionView>().Single();
        TextBlock[] texts = question.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.Text == app.ViewModel.BackupQuestion?.Message || text.Text == app.ViewModel.BackupQuestion?.Detail)
            .ToArray();
        Assert.Equal(2, texts.Length);
        Assert.All(texts, app.AssertFullyVisible);
        Assert.All(texts, text => Assert.True(text.Bounds.Width >= 300, $"The text is only {text.Bounds.Width} px wide"));
        Assert.Equal(isDifferentDrive ? 4 : 3, FindAnswers(app).Length);
        Assert.All(FindAnswers(app), app.AssertFullyVisible);

        ScrollViewer list = app.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(area => area.Name == "EmptyFileList");
        Assert.True(list.Bounds.Height >= 200, $"Only {list.Bounds.Height} px are left below the question");
    }

    [AvaloniaFact]
    public async Task ANewNameWhileTheQuestionIsOpen_IsShownThereAndKeepsTheFocus()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        Directory.Delete(app.ViewModel.Setup.Destinations[1].RootPath);
        await app.VerifyAsync();
        app.Find<Button>("Rename Backup 2").Focus(NavigationMethod.Tab);

        Press(app, PhysicalKey.Enter);
        app.Window.KeyTextInput("Studio NAS");
        Press(app, PhysicalKey.Enter);

        app.AssertFullyVisible(app.Window.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == "Studio NAS is not connected."));
        Assert.Equal("Rename Studio NAS", GetFocusedName(app));
    }

    /// <summary>
    /// Puts another drive at the path of a backup, and waits until the window has noticed it.
    /// </summary>
    internal static void ChangeDrive(MainWindowHarness app, BackupDestinationViewModel backup)
    {
        backup.VolumeId = "FIRST";
        app.Volumes.Ids[backup.Name] = "SECOND";
        Activate(app);
    }

    // Like coming back from the file manager.
    private static void Activate(MainWindowHarness app)
    {
        app.Window.Activate();
        app.Settle();
        app.WaitForBackups();
    }

    private static BackupCard FindCard(MainWindowHarness app, BackupDestinationViewModel backup) =>
        app.Window.GetVisualDescendants().OfType<BackupCard>().Single(card => card.DataContext == backup);

    private static StatusMark FindMark(MainWindowHarness app, BackupDestinationViewModel backup) =>
        FindCard(app, backup).GetVisualDescendants().OfType<StatusMark>().Single();

    private static ProgressBar FindSpace(MainWindowHarness app, BackupDestinationViewModel backup) =>
        FindCard(app, backup).GetVisualDescendants().OfType<ProgressBar>().Single();

    private static Button[] FindAnswers(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<BackupQuestionView>().Single()
            .GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).ToArray();

    private static string? GetFocusedName(MainWindowHarness app) => ControlAutomationPeer.CreatePeerForElement(
        Assert.IsAssignableFrom<Control>(app.Window.FocusManager.GetFocusedElement())).GetName();

    private static void Press(MainWindowHarness app, PhysicalKey key)
    {
        app.Window.KeyPressQwerty(key, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        app.Settle();
    }
}
