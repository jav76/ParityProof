using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class SetupPanelTests : MainWindowTest
{
    [AvaloniaFact]
    public void ModeOptions_AreChosenWithTheArrowKeys()
    {
        MainWindowHarness app = Open(1280, 1000, backupCount: 1);
        ListBoxItem[] options = FindModeOptions(app);
        AssertChosen(app, options, VerificationMode.Quick, "Quick");

        options[1].Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowUp);
        AssertChosen(app, options, VerificationMode.SuperFast, "Super-Fast");
        Press(app, PhysicalKey.ArrowDown);
        Press(app, PhysicalKey.ArrowDown);
        AssertChosen(app, options, VerificationMode.Deep, "Deep Probe");
        Press(app, PhysicalKey.ArrowDown);
        AssertChosen(app, options, VerificationMode.Full, "Full");
    }

    [AvaloniaFact]
    public void ModeOptions_AreAScaleThatEndsAtBothSides()
    {
        MainWindowHarness app = Open(1280, 1000, backupCount: 1);
        ListBoxItem[] options = FindModeOptions(app);
        Assert.Equal([true, true, false, false], options.Select(option => option.Classes.Contains("reached")));
        options[1].Focus(NavigationMethod.Tab);

        Press(app, PhysicalKey.ArrowRight);
        AssertChosen(app, options, VerificationMode.Deep, "Deep Probe");
        Assert.Same(options[2], app.Window.FocusManager.GetFocusedElement());
        Assert.Equal([true, true, true, false], options.Select(option => option.Classes.Contains("reached")));

        Press(app, PhysicalKey.End);
        Press(app, PhysicalKey.ArrowRight);
        Press(app, PhysicalKey.ArrowDown);
        AssertChosen(app, options, VerificationMode.Full, "Full");

        Press(app, PhysicalKey.ArrowLeft);
        AssertChosen(app, options, VerificationMode.Deep, "Deep Probe");

        Press(app, PhysicalKey.Home);
        Press(app, PhysicalKey.ArrowLeft);
        Press(app, PhysicalKey.ArrowUp);
        AssertChosen(app, options, VerificationMode.SuperFast, "Super-Fast");
        Assert.Equal([true, false, false, false], options.Select(option => option.Classes.Contains("reached")));
    }

    [AvaloniaFact]
    public void TheTabKey_StopsOnceAtTheCheckDepthAndAtItsDetails()
    {
        MainWindowHarness app = Open(1280, 1000, backupCount: 1);
        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
        app.Settle();
        ListBoxItem[] options = FindModeOptions(app);
        Button details = app.Find<Button>("What each check depth does");
        details.Focus(NavigationMethod.Tab);

        Press(app, PhysicalKey.Enter);
        Control content = Assert.IsAssignableFrom<Control>(Assert.IsType<Flyout>(details.Flyout).Content);
        string?[] texts = content.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
        Assert.All(app.ViewModel.Setup.ModeOptions, option => Assert.Contains(option.Details, texts));
        details.Flyout!.Hide();
        app.Settle();

        details.Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.Tab);
        Assert.Same(options[3], app.Window.FocusManager.GetFocusedElement());
        Press(app, PhysicalKey.Tab);
        Assert.IsType<ComboBox>(app.Window.FocusManager.GetFocusedElement());
    }

    [AvaloniaTheory]
    [InlineData(960, 650, "1.00")]
    [InlineData(960, 650, "1.50")]
    [InlineData(1440, 900, "1.00")]
    public void TheChosenMode_IsNamedAndExplainedBelowTheScale(double width, double height, string scale)
    {
        MainWindowHarness app = Open(width, height, backupCount: 5);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        foreach (VerificationModeOption option in app.ViewModel.Setup.ModeOptions)
        {
            app.ViewModel.Setup.SelectedMode = option.Mode;
            app.Settle();
            TextBlock name = FindText(option.Name);
            TextBlock summary = FindText(option.Summary);
            summary.BringIntoView();
            app.Settle();

            app.AssertFullyVisible(app.Find<ListBox>("Verification Mode"));
            app.AssertFullyVisible(name);
            app.AssertFullyVisible(summary);
            Assert.Single(summary.TextLayout.TextLines);
            ListBoxItem step = FindModeOptions(app).Single(candidate => GetName(candidate) == option.Name);
            Assert.Equal(option.Summary, ControlAutomationPeer.CreatePeerForElement(step).GetHelpText());
        }

        TextBlock FindText(string text) => app.Window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == text);
    }

    [AvaloniaTheory]
    [InlineData("Super-Fast", VerificationMode.SuperFast)]
    [InlineData("Quick", VerificationMode.Quick)]
    [InlineData("Deep Probe", VerificationMode.Deep)]
    [InlineData("Full", VerificationMode.Full)]
    public void ModeOption_IsChosenWithTheMouse(string name, VerificationMode expected)
    {
        MainWindowHarness app = Open(1280, 1000, backupCount: 1);
        ListBoxItem[] options = FindModeOptions(app);
        app.ViewModel.Setup.SelectedMode = expected == VerificationMode.Full ? VerificationMode.Quick : VerificationMode.Full;
        app.Settle();

        Avalonia.Point position = app.BoundsInWindow(options.Single(option => GetName(option) == name)).Center;
        app.Window.MouseDown(position, MouseButton.Left);
        app.Window.MouseUp(position, MouseButton.Left);
        app.Settle();

        AssertChosen(app, options, expected, name);
    }

    [AvaloniaFact]
    public void ChosenMode_CannotBeCleared()
    {
        MainWindowHarness app = Open(1280, 1000, backupCount: 1);
        ListBoxItem[] options = FindModeOptions(app);
        int changeCount = 0;
        app.ViewModel.Setup.InputsChanged += (_, _) => changeCount++;

        Avalonia.Point position = app.BoundsInWindow(options[1]).Center;
        app.Window.MouseDown(position, MouseButton.Left, RawInputModifiers.Control);
        app.Window.MouseUp(position, MouseButton.Left, RawInputModifiers.Control);
        app.Settle();
        AssertChosen(app, options, VerificationMode.Quick, "Quick");

        // What a screen reader can do instead of a click.
        ControlAutomationPeer.CreatePeerForElement(options[1]).GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
        app.Settle();
        AssertChosen(app, options, VerificationMode.Quick, "Quick");

        // A change would take the verdict away.
        Assert.Equal(0, changeCount);
    }

    [AvaloniaTheory]
    [InlineData(2)]
    [InlineData(5)]
    public void ASmallWindow_OpensWithTheCardAtTheTop(int backupCount)
    {
        MainWindowHarness app = Open(960, 650, backupCount);

        app.AssertFullyVisible(app.Find<TextBox>("Source Media Storage Path"));
    }

    [AvaloniaTheory]
    [InlineData(84.9, DriveSpaceLevel.Normal, "TextMuted")]
    [InlineData(85, DriveSpaceLevel.Low, "StatusPartial")]
    [InlineData(94.9, DriveSpaceLevel.Low, "StatusPartial")]
    [InlineData(95, DriveSpaceLevel.Critical, "StatusMissing")]
    public void DriveSpace_IsColoredOnlyWhenItRunsOut(double usedPercentage, DriveSpaceLevel expectedLevel, string expectedToken)
    {
        MainWindowHarness app = Open(1280, 1000, backupCount: 1);

        app.ViewModel.Setup.Destinations[0].CapacityUsedPercentage = usedPercentage;
        app.Settle();

        Assert.Equal(expectedLevel, app.ViewModel.Setup.Destinations[0].SpaceLevel);
        Assert.Same(app.Window.FindResource(app.Window.ActualThemeVariant, expectedToken), app.Find<ProgressBar>("Used Space").Foreground);
    }

    private static ListBoxItem[] FindModeOptions(MainWindowHarness app) =>
        app.Find<ListBox>("Verification Mode").GetVisualDescendants().OfType<ListBoxItem>().ToArray();

    private static void AssertChosen(MainWindowHarness app, ListBoxItem[] options, VerificationMode mode, string name)
    {
        Assert.Equal(mode, app.ViewModel.Setup.SelectedMode);
        Assert.Equal([name], options.Where(IsAnnouncedAsSelected).Select(GetName));
    }

    private static bool IsAnnouncedAsSelected(Control control) =>
        Assert.IsAssignableFrom<ISelectionItemProvider>(ControlAutomationPeer.CreatePeerForElement(control)).IsSelected;

    private static string? GetName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static void Press(MainWindowHarness app, PhysicalKey key)
    {
        app.Window.KeyPressQwerty(key, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        app.Settle();
    }
}
