using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class ShortcutTests : MainWindowTest
{
    private static readonly (PhysicalKey Key, RawInputModifiers Modifiers, string Announcement)[] _operations =
    [
        (PhysicalKey.R, RawInputModifiers.Control, "Check started."),
        (PhysicalKey.F5, RawInputModifiers.None, "Check started."),
        (PhysicalKey.D, RawInputModifiers.Control, "Duplicate scan started."),
        (PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift, "Copy started.")
    ];

    public static TheoryData<PhysicalKey, RawInputModifiers, string, string> OperationsFromEveryFocus
    {
        get
        {
            TheoryData<PhysicalKey, RawInputModifiers, string, string> data = new();
            foreach ((PhysicalKey key, RawInputModifiers modifiers, string announcement) in _operations)
            {
                foreach (string focus in new[] { "Nothing", "Button", "Search", "File list", "Edge of a panel", "Name of a backup", "Flyout" })
                {
                    data.Add(key, modifiers, announcement, focus);
                }
            }

            return data;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(OperationsFromEveryFocus))]
    public async Task Operations_StartOnceFromTheKeyboard(
        PhysicalKey key,
        RawInputModifiers modifiers,
        string announcement,
        string focus)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.WriteCardPhoto();
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();
        MoveFocusTo(app, focus);
        List<string> announcements = [];
        int starts = 0;
        app.ViewModel.PropertyChanged += (_, e) =>
            starts += e.PropertyName == nameof(MainViewModel.IsOperationActive) && app.ViewModel.IsOperationActive ? 1 : 0;
        app.ViewModel.Run.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunViewModel.Announcement))
            {
                announcements.Add(app.ViewModel.Run.Announcement);
            }
        };

        Press(app, key, modifiers);
        await app.WaitUntilOperationEndsAsync();

        Assert.Equal(1, starts);
        Assert.Equal(announcement, announcements.First());
    }

    [AvaloniaFact]
    public async Task ControlP_Pauses()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        await app.StartVerifyingAsync();

        Press(app, PhysicalKey.P, RawInputModifiers.Control);

        Assert.Equal("Pausing...", app.ViewModel.Run.Display.PauseButtonText);
    }

    [AvaloniaFact]
    public async Task ListShortcuts_StillWork()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        MainViewModel vm = app.ViewModel;

        foreach ((PhysicalKey key, string tab) in new[]
            {
                (PhysicalKey.Digit2, "Verified"), (PhysicalKey.Digit3, "Missing"), (PhysicalKey.Digit4, "Partial"),
                (PhysicalKey.Digit5, "Corrupt"), (PhysicalKey.Digit6, "Duplicates"), (PhysicalKey.Digit1, "All")
            })
        {
            Press(app, key, RawInputModifiers.Control);
            Assert.Equal(tab, vm.ActiveTab);
        }

        Press(app, PhysicalKey.F, RawInputModifiers.Control);
        Assert.Same(app.Find<TextBox>("Search Media Files"), app.Window.FocusManager.GetFocusedElement());

        vm.SelectedMediaItem = vm.FilteredItems[0];
        Assert.True(vm.IsInspectorOpen);
        Press(app, PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(vm.IsInspectorOpen);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Equal, PhysicalKey.Minus, PhysicalKey.Digit0)]
    [InlineData(PhysicalKey.NumPadAdd, PhysicalKey.NumPadSubtract, PhysicalKey.NumPad0)]
    public void TextSizeShortcuts_StillWork(PhysicalKey larger, PhysicalKey smaller, PhysicalKey reset)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);

        Press(app, larger, RawInputModifiers.Control);
        Assert.Equal(1.1, app.ViewModel.TextScale);
        Press(app, smaller, RawInputModifiers.Control);
        Press(app, smaller, RawInputModifiers.Control);
        Assert.Equal(0.9, app.ViewModel.TextScale);
        Press(app, reset, RawInputModifiers.Control);
        Assert.Equal(1, app.ViewModel.TextScale);
    }

    // Keys that type or edit must not start anything.
    [AvaloniaFact]
    public async Task Typing_WinsInTheSearch()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();
        int starts = 0;
        app.ViewModel.PropertyChanged += (_, e) => starts += e.PropertyName == nameof(MainViewModel.IsOperationActive) ? 1 : 0;
        MoveFocusTo(app, "Search");

        foreach ((PhysicalKey key, string text) in new[]
            {
                (PhysicalKey.R, "r"), (PhysicalKey.D, "d"), (PhysicalKey.P, "p"), (PhysicalKey.F, "f"),
                (PhysicalKey.Digit3, "3"), (PhysicalKey.Equal, "="), (PhysicalKey.Minus, "-"), (PhysicalKey.Digit0, "0")
            })
        {
            Press(app, key, RawInputModifiers.None);
            app.Window.KeyTextInput(text);
        }

        Assert.Equal("rdpf3=-0", app.ViewModel.SearchText);
        Press(app, PhysicalKey.A, RawInputModifiers.Control);
        Press(app, PhysicalKey.C, RawInputModifiers.Control);
        Press(app, PhysicalKey.Backspace, RawInputModifiers.None);
        Assert.Equal(string.Empty, app.ViewModel.SearchText);
        Assert.Equal((0, "All", 1), (starts, app.ViewModel.ActiveTab, app.ViewModel.TextScale));
    }

    [AvaloniaFact]
    public async Task Escape_EndsRenamingABackupBeforeItClosesTheInspector()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
        MoveFocusTo(app, "Name of a backup");

        Press(app, PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(app.ViewModel.Setup.Destinations[0].IsRenaming);
        Assert.True(app.ViewModel.IsInspectorOpen);

        Press(app, PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(app.ViewModel.IsInspectorOpen);
    }

    [AvaloniaFact]
    public void ControlF_SelectsTheSearchText()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.ViewModel.ActiveTab = "Duplicates";
        app.ViewModel.SearchText = "IMG";
        app.Settle();

        Press(app, PhysicalKey.F, RawInputModifiers.Control);
        app.Window.KeyTextInput("MVI");

        Assert.Equal("MVI", app.ViewModel.SearchText);
    }

    [AvaloniaFact]
    public async Task EveryShortcut_IsDeclaredOnce()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();

        List<KeyGesture> gestures = app.Window.KeyBindings.Select(binding => binding.Gesture).ToList();
        Assert.Equal(19, gestures.Count);
        Assert.Equal(gestures.Count, gestures.Distinct().Count());
        Assert.All(
            app.Window.GetVisualDescendants().OfType<Control>(),
            control => Assert.Null(HotKeyManager.GetHotKey(control)));
    }

    [AvaloniaFact]
    public void AboutPanel_ListsEveryShortcut()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        Button button = app.Find<Button>("About ParityProof");
        button.Flyout!.ShowAt(button);
        app.Settle();

        Control panel = Assert.IsAssignableFrom<Control>(Assert.IsType<Flyout>(button.Flyout).Content);
        string[] texts = panel.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text!).ToArray();
        Assert.Equal(
            [
                "Check the backups", "Ctrl+R or F5",
                "Copy files to the backups", "Ctrl+Shift+C",
                "Scan for duplicates", "Ctrl+D",
                "Pause or resume", "Ctrl+P",
                "Search files", "Ctrl+F",
                "Show all files", "Ctrl+1",
                "Show verified files", "Ctrl+2",
                "Show missing files", "Ctrl+3",
                "Show partial files", "Ctrl+4",
                "Show corrupt files", "Ctrl+5",
                "Show duplicates", "Ctrl+6",
                "Close the inspector", "Esc",
                "Larger text", "Ctrl++",
                "Smaller text", "Ctrl+-",
                "Normal text size", "Ctrl+0"
            ],
            texts[(Array.IndexOf(texts, "Shortcuts") + 1)..]);
        app.AssertFullyVisible(panel.GetVisualDescendants().OfType<TextBlock>().Last());
        button.Flyout.Hide();
    }

    [AvaloniaFact]
    public async Task TooltipsAndNames_ShowTheKeys()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
        app.Settle();
        app.ViewModel.ActiveTab = "Duplicates";
        app.Settle();

        string[] texts = app.Window.GetVisualDescendants().OfType<Control>()
            .SelectMany(control => new[] { ToolTip.GetTip(control) as string, AutomationProperties.GetName(control) })
            .OfType<string>()
            .ToArray();

        Assert.Contains("Text size (Ctrl++, Ctrl+-, Ctrl+0) and theme", texts);
        Assert.Contains("Ctrl+R", texts);
        Assert.Contains("Check again (Ctrl+R)", texts);
        Assert.Contains("Pause or Resume Current Operation (Ctrl+P)", texts);
        Assert.Contains("Copies the files to every backup that needs them, then checks again (Ctrl+Shift+C)", texts);
        Assert.Contains("Search media by filename or relative path (Ctrl+F)", texts);
        Assert.Contains("Close Inspector (Esc)", texts);
        Assert.Contains("Scan for duplicates again (Ctrl+D)", texts);

        // A shortcut that does not exist stays in its brackets.
        Assert.DoesNotContain(texts, text => text.Contains('['));
    }

    private static void MoveFocusTo(MainWindowHarness app, string place)
    {
        switch (place)
        {
            case "Nothing":
                app.Window.FocusManager.Focus(null);
                break;
            case "Button":
                app.Find<Button>("Check again").Focus();
                break;
            case "Search":
                app.Find<TextBox>("Search Media Files").Focus();
                break;
            case "File list":
                app.Window.GetVisualDescendants().OfType<DataGrid>().Single().Focus();
                break;
            case "Edge of a panel":
                app.Find<PanelSplitter>("Width of the setup").Focus();
                break;
            case "Name of a backup":
                app.Find<Button>("Rename Backup 1").Focus(NavigationMethod.Tab);
                Press(app, PhysicalKey.Enter, RawInputModifiers.None);
                break;
            case "Flyout":
                Button button = app.Find<Button>("Text and Interface Scaling");
                button.Flyout!.ShowAt(button);
                app.Settle();
                app.Find<Button>("Increase text scaling").Focus();
                break;
        }

        app.Settle();
        Assert.Equal(place != "Nothing", app.Window.FocusManager.GetFocusedElement() is not null);
        Assert.True(place != "Name of a backup" || app.Window.FocusManager.GetFocusedElement() is TextBox);
    }

    private static void Press(MainWindowHarness app, PhysicalKey key, RawInputModifiers modifiers)
    {
        app.Window.KeyPressQwerty(key, modifiers);
        app.Window.KeyReleaseQwerty(key, modifiers);
        app.Settle();
    }
}
