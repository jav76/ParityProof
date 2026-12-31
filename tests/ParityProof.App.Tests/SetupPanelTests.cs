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

    [AvaloniaTheory]
    [InlineData("Super-Fast", VerificationMode.SuperFast)]
    [InlineData("Quick", VerificationMode.Quick)]
    [InlineData("Deep Probe", VerificationMode.Deep)]
    [InlineData("Full", VerificationMode.Full)]
    public void ModeOption_IsChosenWithTheMouse(string name, VerificationMode expected)
    {
        MainWindowHarness app = Open(1280, 1000, backupCount: 1);
        ListBoxItem[] options = FindModeOptions(app);
        app.ViewModel.SelectedMode = expected == VerificationMode.Full ? VerificationMode.Quick : VerificationMode.Full;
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

        Avalonia.Point position = app.BoundsInWindow(options[1]).Center;
        app.Window.MouseDown(position, MouseButton.Left, RawInputModifiers.Control);
        app.Window.MouseUp(position, MouseButton.Left, RawInputModifiers.Control);
        app.Settle();
        AssertChosen(app, options, VerificationMode.Quick, "Quick");

        // What a screen reader can do instead of a click.
        ControlAutomationPeer.CreatePeerForElement(options[1]).GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
        app.Settle();
        AssertChosen(app, options, VerificationMode.Quick, "Quick");
    }

    [AvaloniaFact]
    public void ASmallWindow_OpensWithTheCardAtTheTop()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 2);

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

        app.ViewModel.Destinations[0].CapacityUsedPercentage = usedPercentage;
        app.Settle();

        Assert.Equal(expectedLevel, app.ViewModel.Destinations[0].SpaceLevel);
        Assert.Same(app.Window.FindResource(app.Window.ActualThemeVariant, expectedToken), app.Find<ProgressBar>("Used Space").Foreground);
    }

    private static ListBoxItem[] FindModeOptions(MainWindowHarness app) =>
        app.Find<ListBox>("Verification Mode").GetVisualDescendants().OfType<ListBoxItem>().ToArray();

    private static void AssertChosen(MainWindowHarness app, ListBoxItem[] options, VerificationMode mode, string name)
    {
        Assert.Equal(mode, app.ViewModel.SelectedMode);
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
