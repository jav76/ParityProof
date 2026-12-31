using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class IconTests : MainWindowTest
{
    private const string REMOVE_BACKUP = "Remove Backup 1";

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 950)]
    public async Task IconOnlyButtons_HaveANameAndATooltipInEveryState(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        AssertIconsAreExplained(app, REMOVE_BACKUP, "Remove Backup 2", "Decrease text scaling", "Increase text scaling");

        app.WriteCardPhoto();
        app.ViewModel.ActiveTab = "Duplicates";
        app.Settle();
        AssertIconsAreExplained(app, REMOVE_BACKUP);

        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();
        Assert.True(app.ViewModel.IsDuplicateAllClear);
        AssertIconsAreExplained(app, REMOVE_BACKUP);

        app.DuplicateAnalyzer.Result = DuplicatesViewTests.CreateResult();
        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();
        Assert.Equal(
            ["Copy Full Path", "Copy Relative Path", "Open in Default App", "Reveal in File Manager"],
            AssertIconsAreExplained(app, REMOVE_BACKUP));

        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
        app.Settle();
        Assert.True(app.ViewModel.IsInspectorOpen);
        Assert.Equal(
            [
                "Copy Full Path", "Copy Relative Path", "Copy xxHash Checksum", "Inspect Details", "Open in Default App",
                "Reveal in File Manager"
            ],
            AssertIconsAreExplained(app, REMOVE_BACKUP, "Close Inspector (Esc)"));

        await app.StartVerifyingAsync();
        AssertIconsAreExplained(app, REMOVE_BACKUP);

        await app.PauseVerifyingAsync();
        AssertIconsAreExplained(app, REMOVE_BACKUP);

        app.ViewModel.RequestCancelCommand.Execute(null);
        app.Settle();
        AssertIconsAreExplained(app, REMOVE_BACKUP);
    }

    [AvaloniaFact]
    public async Task PauseButton_ShowsWhatItDoes()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        await app.StartVerifyingAsync();
        Button button = app.Find<Button>("Pause or Resume");
        Assert.Equal(("IconPause", "Pause"), GetIconAndText(button));

        app.ViewModel.RequestPauseResumeCommand.Execute(null);
        app.Settle();
        Assert.False(button.IsEffectivelyEnabled);
        Assert.Equal(("IconPause", "Pausing..."), GetIconAndText(button));

        app.ViewModel.RequestPauseResumeCommand.Execute(null);
        await app.PauseVerifyingAsync();
        Assert.True(button.IsEffectivelyEnabled);
        Assert.Equal(("IconResume", "Resume"), GetIconAndText(button));

        app.ViewModel.RequestPauseResumeCommand.Execute(null);
        app.Settle();
        Assert.Equal(("IconPause", "Pause"), GetIconAndText(button));
    }

    [AvaloniaFact]
    public async Task ButtonsWithAnIconAndALabel_AreReadOnce()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        Assert.Equal(
            [
                "Add Backup Destination Folder", "Export report", "Toggle Column Visibility", "Toggle Media Inspector Panel (Esc)"
            ],
            AssertLabelsAreHiddenFromScreenReaders(app));

        await app.StartVerifyingAsync();
        string[] running = AssertLabelsAreHiddenFromScreenReaders(app);
        Assert.Contains("Pause or Resume Current Operation (Ctrl+P)", running);
        Assert.Contains("Cancel Active Operation", running);
    }

    [AvaloniaTheory]
    [InlineData("primary", "ActionPrimaryText")]
    [InlineData("secondary", "TextPrimary")]
    [InlineData("quiet", "TextPrimary")]
    public void IconInAButton_HasTheColorOfItsText(string buttonClass, string token)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 0);
        Icon icon = new() { Data = FindIcon("IconPlus") };
        Button button = new() { Content = new StackPanel { Children = { icon, new TextBlock { Text = "Add" } } }, Classes = { buttonClass } };
        app.Window.Content = button;
        app.Settle();
        Assert.Equal((FindColor(token), FindColor(token)), GetColors(button));

        button.IsEnabled = false;
        app.Settle();
        Assert.Equal((FindColor("TextMuted"), FindColor("TextMuted")), GetColors(button));
    }

    [AvaloniaFact]
    public void IconInAMenu_HasTheColorOfItsText()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 0);
        MenuItem item = new() { Header = "Copy", Icon = new Icon { Data = FindIcon("IconCopy") } };
        ContextMenu menu = new() { Items = { item } };
        menu.Open(app.Window);
        app.Settle();
        (Color icon, Color text) enabled = GetColors(item);
        Assert.Equal(FindColor("TextPrimary"), enabled.text);
        Assert.Equal(enabled.text, enabled.icon);

        item.IsEnabled = false;
        app.Settle();
        (Color icon, Color text) disabled = GetColors(item);
        Assert.NotEqual(enabled.text, disabled.text);
        Assert.Equal(disabled.text, disabled.icon);
        menu.Close();
    }

    [AvaloniaFact]
    public void FileTypes_HaveTheirOwnGrayIcon()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 0);
        StackPanel panel = new();
        panel.Children.AddRange(Enum.GetValues<MediaCategory>().Select(category => new FileTypeIcon { Category = category }));
        app.Window.Content = panel;
        app.Settle();

        Assert.Equal(
            ["IconRawPhoto", "IconPhoto", "IconVideo", "IconSidecar", "IconFile", "IconAudio"],
            panel.GetVisualDescendants().OfType<Icon>().Select(GetIconName));
        Assert.All(
            panel.GetVisualDescendants().OfType<Path>(),
            line => Assert.Equal(FindColor("TextSecondary"), ColorOf(line.Stroke)));
    }

    [AvaloniaFact]
    public async Task FileList_NamesTheFileTypeForScreenReadersAndInATooltip()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        FileTypeIcon type = app.Window.GetVisualDescendants().OfType<FileTypeIcon>().First(icon => icon.IsEffectivelyVisible);

        AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(type);

        Assert.Equal("RAW Photo", ToolTip.GetTip(type));
        Assert.Equal("RAW Photo", peer.GetName());
        Assert.Equal(AutomationControlType.Image, peer.GetAutomationControlType());
        Assert.True(peer.IsControlElement());
        Assert.False(ControlAutomationPeer.CreatePeerForElement(new Icon()).IsControlElement());

        // A point between the lines of the icon, where nothing is drawn
        Point corner = app.BoundsInWindow(type).TopLeft + new Point(1, 1);
        Assert.Same(type, (app.Window.InputHitTest(corner) as Visual)?.FindAncestorOfType<FileTypeIcon>(includeSelf: true));
    }

    [AvaloniaFact]
    public void Icons_FitInTheirBox()
    {
        ResourceDictionary resources = Assert.IsType<ResourceDictionary>(
            AvaloniaXamlLoader.Load(new Uri("avares://ParityProof.App/Themes/Icons.axaml")));
        string[] names = resources.Keys.OfType<string>().ToArray();

        Assert.True(names.Length > 15);
        Assert.All(names, name =>
        {
            Rect drawing = FindIcon(name).Bounds;
            Assert.True(new Rect(1, 1, 14, 14).Contains(drawing), $"{name} is drawn at {drawing}");
        });
    }

    /// <summary>
    /// Checks the window, and one after the other everything that a button or a right click opens.
    /// </summary>
    /// <param name="app">The open window.</param>
    /// <param name="expected">Names of buttons that must be among the checked ones.</param>
    /// <returns>The items of the context menus, without repetitions.</returns>
    private static string[] AssertIconsAreExplained(MainWindowHarness app, params string[] expected)
    {
        HashSet<string> checkedButtons = [.. AssertVisibleIconButtonsAreExplained(app)];
        Control[] controls = app.Window.GetVisualDescendants().OfType<Control>()
            .Where(control => control.IsEffectivelyVisible)
            .ToArray();

        Button[] flyoutButtons = controls.OfType<Button>().Where(button => button.Flyout is not null).ToArray();
        Assert.NotEmpty(flyoutButtons);
        foreach (Button button in flyoutButtons)
        {
            button.Flyout!.ShowAt(button);
            app.Settle();
            Assert.True(button.Flyout.IsOpen);
            checkedButtons.UnionWith(AssertVisibleIconButtonsAreExplained(app));
            button.Flyout.Hide();
            app.Settle();
        }

        SortedSet<string> menuItems = new(StringComparer.Ordinal);
        foreach (Control control in controls.Where(control => control.ContextMenu is not null))
        {
            control.ContextMenu!.Open(control);
            app.Settle();
            foreach (MenuItem item in control.ContextMenu.GetVisualDescendants().OfType<MenuItem>().Where(item => item.Header is not "-"))
            {
                Assert.IsType<Icon>(item.Icon);
                menuItems.Add(Assert.IsType<string>(item.Header));
            }

            control.ContextMenu.Close();
            app.Settle();
        }

        Assert.Subset(checkedButtons, expected.ToHashSet());
        return [.. menuItems];
    }

    private static IEnumerable<string> AssertVisibleIconButtonsAreExplained(MainWindowHarness app)
    {
        // The buttons of a scroll bar belong to the stock control. Nobody reaches them with the keyboard.
        Button[] buttons = app.Window.GetVisualDescendants().OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && button.TemplatedParent is not ScrollBar && !HasWords(GetText(button)))
            .ToArray();
        return buttons.Select(button =>
        {
            string? name = ControlAutomationPeer.CreatePeerForElement(button).GetName();
            Assert.True(HasWords(name), $"The button \"{GetText(button)}\" at {app.BoundsInWindow(button)} has no accessible name");

            // A check box is not an icon: what it does is written next to it.
            Assert.True(button is CheckBox || HasWords(ToolTip.GetTip(button) as string), $"\"{name}\" has no tooltip");
            return name!;
        }).ToArray();
    }

    /// <summary>
    /// Checks every visible button with an icon and a label. Its accessible name already says what the label says.
    /// </summary>
    /// <param name="app">The open window.</param>
    /// <returns>The accessible names of the checked buttons, sorted.</returns>
    private static string[] AssertLabelsAreHiddenFromScreenReaders(MainWindowHarness app)
    {
        List<string> names = [];
        foreach (Button button in app.Window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible))
        {
            TextBlock[] labels = button.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).ToArray();
            if (labels.Length == 0 || !button.GetVisualDescendants().OfType<Icon>().Any())
            {
                continue;
            }

            names.Add(ControlAutomationPeer.CreatePeerForElement(button).GetName());
            Assert.All(labels, label => Assert.False(
                ControlAutomationPeer.CreatePeerForElement(label).IsControlElement(), $"\"{label.Text}\" is read a second time"));
        }

        return [.. names.Order(StringComparer.Ordinal)];
    }

    // One letter is an icon too, such as an X to close something.
    private static bool HasWords(string? text) => text?.Count(char.IsLetterOrDigit) >= 2;

    private static string GetText(Visual visual) =>
        string.Join(' ', visual.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text));

    private static (string Icon, string Text) GetIconAndText(Button button) =>
        (GetIconName(button.GetVisualDescendants().OfType<Icon>().Single(icon => icon.IsEffectivelyVisible)), GetText(button));

    private static string GetIconName(Icon icon) =>
        new[] { "IconPause", "IconResume", "IconRawPhoto", "IconPhoto", "IconVideo", "IconSidecar", "IconFile", "IconAudio" }
            .Single(name => FindIcon(name) == icon.Data);

    private static (Color Icon, Color Text) GetColors(Visual visual) =>
        (ColorOf(visual.GetVisualDescendants().OfType<Icon>().Single().GetVisualDescendants().OfType<Path>().Single().Stroke),
            ColorOf(visual.GetVisualDescendants().OfType<TextBlock>().First(text => !string.IsNullOrEmpty(text.Text)).Foreground));

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static Color FindColor(string token) => Find<SolidColorBrush>(token).Color;

    private static Geometry FindIcon(string name) => Find<StreamGeometry>(name);

    private static T Find<T>(string key)
    {
        Application app = Application.Current!;
        Assert.True(app.TryGetResource(key, app.ActualThemeVariant, out object? value), $"{key} does not exist");
        return Assert.IsType<T>(value);
    }
}
