using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The choice between the theme of the system, light and dark. The headless system starts with a light theme.
/// </summary>
public sealed class ThemeChoiceTests : MainWindowTest
{
    private const string LIGHT_WINDOW = "#fff4f4f2";
    private const string DARK_WINDOW = "#ff161616";

    [AvaloniaFact]
    public void ByDefault_TheWindowFollowsTheSystemWhileItIsOpen()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        Assert.Equal(ThemeChoice.System, app.ViewModel.Theme);
        AssertBackground(app, LIGHT_WINDOW);

        ChangeSystemTheme(app, PlatformThemeVariant.Dark);
        AssertBackground(app, DARK_WINDOW);

        ChangeSystemTheme(app, PlatformThemeVariant.Light);
        AssertBackground(app, LIGHT_WINDOW);
    }

    [AvaloniaTheory]
    [InlineData(ThemeChoice.Light, LIGHT_WINDOW)]
    [InlineData(ThemeChoice.Dark, DARK_WINDOW)]
    public void AChosenTheme_StaysWhenTheSystemChanges(ThemeChoice choice, string expected)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.ViewModel.Theme = choice;

        ChangeSystemTheme(app, PlatformThemeVariant.Dark);
        AssertBackground(app, expected);
        ChangeSystemTheme(app, PlatformThemeVariant.Light);
        AssertBackground(app, expected);

        ChangeSystemTheme(app, PlatformThemeVariant.Dark);
        app.ViewModel.Theme = ThemeChoice.System;
        AssertBackground(app, DARK_WINDOW);
    }

    [AvaloniaFact]
    public async Task ChangeOfTheme_KeepsTheVerdictAndRecolorsTheResults()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified];
        app.ViewModel.Theme = ThemeChoice.Dark;
        await app.VerifyAsync();
        Assert.Equal("#ff3d9a74", GetVerdictEdge(app));
        Assert.Equal("#ff3d9a74", GetMarkInFileList(app));

        app.ViewModel.Theme = ThemeChoice.Light;
        app.Settle();

        Assert.Equal("#ff0a6852", GetVerdictEdge(app));
        Assert.Equal("#ff0a6852", GetMarkInFileList(app));
        Assert.Equal(SafetyVerdictKind.Safe, app.ViewModel.Verdict.Kind);
        Assert.Single(app.ViewModel.FilteredItems);
    }

    [AvaloniaFact]
    public async Task ChangeOfTheme_WorksWhileACheckRuns()
    {
        MainWindowHarness app = Open(1280, 950, backupCount: 1);
        app.ViewModel.Theme = ThemeChoice.Dark;
        await app.StartVerifyingAsync();
        Assert.Equal("#ff767672", GetVerdictEdge(app));
        Assert.Equal("#ffb4b4b0", GetProgressColor(app));

        ListBoxItem[] choices = OpenChoices(app);
        Click(app, choices[1]);

        Assert.Equal(ThemeChoice.Light, app.ViewModel.Theme);
        Assert.Equal("#ff6e6e6a", GetVerdictEdge(app));
        Assert.Equal("#ff4c4c49", GetProgressColor(app));
        Assert.True(app.ViewModel.IsOperationActive);
    }

    [AvaloniaFact]
    public void Choices_WorkWithTheKeyboardAndAreAnnounced()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        ListBoxItem[] choices = OpenChoices(app);
        ListBox list = app.Find<ListBox>("Theme");
        Assert.Equal("Theme", ControlAutomationPeer.CreatePeerForElement(list).GetName());
        Assert.Equal(["System", "Light", "Dark"], choices.Select(choice => ControlAutomationPeer.CreatePeerForElement(choice).GetName()));
        Assert.All(choices, app.AssertFullyVisible);
        AssertChosen(app, choices, ThemeChoice.System);

        choices[0].Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowRight);
        AssertChosen(app, choices, ThemeChoice.Light);
        Press(app, PhysicalKey.ArrowRight);
        AssertChosen(app, choices, ThemeChoice.Dark);
        AssertBackground(app, DARK_WINDOW);
        Press(app, PhysicalKey.ArrowLeft);
        AssertChosen(app, choices, ThemeChoice.Light);
    }

    [AvaloniaFact]
    public void ChosenTheme_CannotBeCleared()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        ListBoxItem[] choices = OpenChoices(app);
        Click(app, choices[1]);

        Click(app, choices[1], RawInputModifiers.Control);
        AssertChosen(app, choices, ThemeChoice.Light);

        choices[1].Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.Space, RawInputModifiers.Control);
        AssertChosen(app, choices, ThemeChoice.Light);

        Click(app, choices[2], RawInputModifiers.Control);
        AssertChosen(app, choices, ThemeChoice.Dark);

        Unselect(app, choices[2]);
        AssertChosen(app, choices, ThemeChoice.Dark);
    }

    [AvaloniaTheory]
    [InlineData(ThemeChoice.System)]
    [InlineData(ThemeChoice.Light)]
    [InlineData(ThemeChoice.Dark)]
    public void OpeningTheMenu_DoesNotChangeTheTheme(ThemeChoice choice)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.ViewModel.Theme = choice;
        List<string?> changes = [];
        app.ViewModel.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        for (int i = 0; i < 2; i++)
        {
            AssertChosen(app, OpenChoices(app), choice);
            app.Find<Button>("Text and Interface Scaling").Flyout!.Hide();
            app.Settle();
        }

        Assert.DoesNotContain("Theme", changes);
    }

    [AvaloniaFact]
    public void ClosingTheMenu_KeepsTheChoice()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        Click(app, OpenChoices(app)[2]);

        app.Find<Button>("Text and Interface Scaling").Flyout!.Hide();
        app.Settle();
        Assert.Equal(ThemeChoice.Dark, app.ViewModel.Theme);

        AssertChosen(app, OpenChoices(app), ThemeChoice.Dark);
    }

    private static void ChangeSystemTheme(MainWindowHarness app, PlatformThemeVariant theme)
    {
        Assert.IsAssignableFrom<ScriptedPlatformSettings>(Application.Current!.PlatformSettings).ChangeTheme(theme);
        app.Settle();
    }

    private static ListBoxItem[] OpenChoices(MainWindowHarness app)
    {
        Button button = app.Find<Button>("Text and Interface Scaling");
        button.Flyout!.ShowAt(button);
        app.Settle();
        return app.Find<ListBox>("Theme").GetVisualDescendants().OfType<ListBoxItem>().ToArray();
    }

    // What a screen reader can do instead of a click.
    private static void Unselect(MainWindowHarness app, ListBoxItem choice)
    {
        ControlAutomationPeer.CreatePeerForElement(choice).GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
        app.Settle();
    }

    private static void AssertChosen(MainWindowHarness app, ListBoxItem[] choices, ThemeChoice expected)
    {
        Assert.Equal(expected, app.ViewModel.Theme);
        Assert.Equal(
            [expected.ToString()],
            choices.Select(ControlAutomationPeer.CreatePeerForElement)
                .Where(peer => peer.GetProvider<ISelectionItemProvider>()?.IsSelected == true)
                .Select(peer => peer.GetName()));
    }

    private static void AssertBackground(MainWindowHarness app, string expected)
    {
        app.Settle();
        Assert.Equal(expected, GetColor(app.Window.Background));
    }

    private static string GetVerdictEdge(MainWindowHarness app) => GetColor(
        app.Window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "VerdictEdge").BorderBrush);

    private static string GetMarkInFileList(MainWindowHarness app) => GetColor(
        app.Window.GetVisualDescendants().OfType<DataGridRow>().First()
            .GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First(path => path.Name == "Mark").Fill);

    private static string GetProgressColor(MainWindowHarness app) => GetColor(
        app.Window.GetVisualDescendants().OfType<ProgressBar>()
            .First(bar => bar.Classes.Contains("operation") && bar.IsEffectivelyVisible).Foreground);

    private static string GetColor(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color.ToString();

    private static void Click(MainWindowHarness app, Control control, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Point center = app.BoundsInWindow(control).Center;
        app.Window.MouseDown(center, MouseButton.Left, modifiers);
        app.Window.MouseUp(center, MouseButton.Left, modifiers);
        app.Settle();
    }

    private static void Press(MainWindowHarness app, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        app.Window.KeyPressQwerty(key, modifiers);
        app.Window.KeyReleaseQwerty(key, modifiers);
        app.Settle();
    }
}
