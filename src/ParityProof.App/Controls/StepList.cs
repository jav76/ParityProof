using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace ParityProof.App.Controls;

/// <summary>
/// A <see cref="ChoiceList"/> whose choices are the steps of a scale, from the least to the most. Each step up to the
/// chosen one has the class <c>reached</c>.
/// </summary>
public sealed class StepList : ChoiceList
{
    public StepList()
    {
        SelectionChanged += OnStepChosen;
    }

    // A ListBox moves with the arrow keys only in a StackPanel, which cannot give the steps equal widths. The scale does
    // not start again at its ends: one key too many must not turn the most thorough step into the least thorough one.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int? step = e.Key switch
        {
            Key.Left or Key.Up => SelectedIndex - 1,
            Key.Right or Key.Down => SelectedIndex + 1,
            Key.Home => 0,
            Key.End => ItemCount - 1,
            _ => null
        };
        if (step is null || e.KeyModifiers != KeyModifiers.None || ItemCount == 0)
        {
            base.OnKeyDown(e);
            return;
        }

        SelectedIndex = Math.Clamp(step.Value, 0, ItemCount - 1);
        ContainerFromIndex(SelectedIndex)?.Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    protected override void ContainerForItemPreparedOverride(Control container, object? item, int index)
    {
        base.ContainerForItemPreparedOverride(container, item, index);
        ShowReached(container, index);
    }

    private void OnStepChosen(object? sender, SelectionChangedEventArgs e)
    {
        for (int index = 0; index < ItemCount; index++)
        {
            if (ContainerFromIndex(index) is { } container)
            {
                ShowReached(container, index);
            }
        }
    }

    private void ShowReached(Control container, int index) => container.Classes.Set("reached", index <= SelectedIndex);
}
