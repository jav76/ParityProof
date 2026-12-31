using System;
using System.Linq;
using Avalonia.Markup.Xaml;

namespace ParityProof.App.Views;

/// <summary>
/// A text with the keys of shortcuts: "Search files ([Search])" becomes "Search files (Ctrl+F)".
/// </summary>
public sealed class WithKeysExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Shortcuts.All.Aggregate(
        text,
        (current, shortcut) => current.Replace($"[{shortcut.Name}]", shortcut.Keys, StringComparison.Ordinal));
}
