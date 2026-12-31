using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

/// <summary>
/// All shortcuts of the window. This is the only place that names their keys: <see cref="CommandsProperty"/> makes them
/// work, <see cref="WithKeysExtension"/> puts them into tooltips and accessible names, and the About panel lists them.
/// </summary>
public static class Shortcuts
{
    public static readonly AttachedProperty<MainViewModel?> CommandsProperty =
        AvaloniaProperty.RegisterAttached<Window, MainViewModel?>("Commands", typeof(Shortcuts));

    static Shortcuts()
    {
        CommandsProperty.Changed.AddClassHandler<Window, MainViewModel?>((window, e) =>
            Bind(window, e.NewValue.GetValueOrDefault()));
    }

    public static IReadOnlyList<Shortcut> All { get; } =
    [
        new("Check", "Check the backups", "Ctrl+R F5", vm => vm.VerifyCommand),
        new("Copy", "Copy files to the backups", "Ctrl+Shift+C", vm => vm.CopyMissingCommand),
        new("ScanDuplicates", "Scan for duplicates", "Ctrl+D", vm => vm.ScanDuplicatesCommand),
        new("Pause", "Pause or resume", "Ctrl+P", vm => vm.RequestPauseResumeCommand),
        new("Search", "Search files", "Ctrl+F", vm => vm.FocusSearchCommand),
        new("ShowAll", "Show all files", "Ctrl+D1", vm => vm.SetActiveTabCommand, "All"),
        new("ShowVerified", "Show verified files", "Ctrl+D2", vm => vm.SetActiveTabCommand, "Verified"),
        new("ShowMissing", "Show missing files", "Ctrl+D3", vm => vm.SetActiveTabCommand, "Missing"),
        new("ShowPartial", "Show partial files", "Ctrl+D4", vm => vm.SetActiveTabCommand, "Partial"),
        new("ShowCorrupt", "Show corrupt files", "Ctrl+D5", vm => vm.SetActiveTabCommand, "Corrupt"),
        new("ShowDuplicates", "Show duplicates", "Ctrl+D6", vm => vm.SetActiveTabCommand, "Duplicates"),
        new("CloseInspector", "Close the inspector", "Escape", vm => vm.CloseInspectorCommand),
        new("LargerText", "Larger text", "Ctrl+OemPlus Ctrl+Add", vm => vm.IncreaseTextScaleCommand),
        new("SmallerText", "Smaller text", "Ctrl+OemMinus Ctrl+Subtract", vm => vm.DecreaseTextScaleCommand),
        new("ResetText", "Normal text size", "Ctrl+D0 Ctrl+NumPad0", vm => vm.ResetTextScaleCommand)
    ];

    public static MainViewModel? GetCommands(Window window) => window.GetValue(CommandsProperty);

    public static void SetCommands(Window window, MainViewModel? value) => window.SetValue(CommandsProperty, value);

    private static void Bind(Window window, MainViewModel? viewModel)
    {
        window.KeyBindings.Clear();
        if (viewModel is not null)
        {
            window.KeyBindings.AddRange(All.SelectMany(shortcut => shortcut.Gestures, (shortcut, gesture) => new KeyBinding
            {
                Gesture = gesture,
                Command = shortcut.GetCommand(viewModel),
                CommandParameter = shortcut.Parameter!
            }));
        }
    }
}
