using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Input.Platform;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

/// <summary>
/// A command that keys start from anywhere in the window.
/// </summary>
/// <param name="Name">Stands for the keys in the text of a <see cref="WithKeysExtension"/>.</param>
/// <param name="Action">What the command does, for the list in the About panel.</param>
/// <param name="Gestures">The keys. Any of them starts the command.</param>
/// <param name="GetCommand">Finds the command.</param>
/// <param name="Parameter">The parameter of the command.</param>
public sealed record Shortcut(
    string Name,
    string Action,
    IReadOnlyList<KeyGesture> Gestures,
    Func<MainViewModel, ICommand> GetCommand,
    string? Parameter = null)
{
    private static readonly KeyGestureFormatInfo _keyNames = new(new Dictionary<Key, string>
    {
        [Key.Escape] = "Esc",
        [Key.NumPad0] = "0"
    });

    public Shortcut(string name, string action, string gesture, Func<MainViewModel, ICommand> getCommand, string? parameter = null)
        : this(name, action, gesture.Split(' ').Select(KeyGesture.Parse).ToList(), getCommand, parameter)
    {
    }

    /// <summary>
    /// The keys to show beside a control, such as "Ctrl+R".
    /// </summary>
    public string Keys => FormatKeys(Gestures[0]);

    /// <summary>
    /// All keys that look different, such as "Ctrl+R or F5".
    /// </summary>
    public string AllKeys => string.Join(" or ", Gestures.Select(FormatKeys).Distinct());

    private static string FormatKeys(KeyGesture gesture) => gesture.ToString("p", _keyNames);
}
