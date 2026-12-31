using System;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ParityProof.App.Controls;

/// <summary>
/// A list with one choice that can be changed but not cleared, like a group of radio buttons.
/// </summary>
public sealed class ChoiceList : ListBox
{
    public ChoiceList()
    {
        SelectionChanged += OnSelectionChanged;
    }

    protected override Type StyleKeyOverride => typeof(ListBox);

    // A ListBox clears the choice on Ctrl+click and Ctrl+Space. SelectionMode.AlwaysSelected does not help: it
    // chooses the first item instead.
    public override bool UpdateSelectionFromEvent(Control container, RoutedEventArgs eventArgs) =>
        container is not ListBoxItem { IsSelected: true } && base.UpdateSelectionFromEvent(container, eventArgs);

    // A screen reader can still clear the choice. It must not come back when the items themselves are gone.
    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SelectedIndex < 0 && e.RemovedItems is [{ } cleared] && Items.Contains(cleared))
        {
            SelectedItem = cleared;
        }
    }
}
