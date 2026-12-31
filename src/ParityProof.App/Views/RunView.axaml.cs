using Avalonia;
using Avalonia.Controls;

namespace ParityProof.App.Views;

/// <summary>
/// Shows the running operation in the place of the verdict: how far it is, how to stop it, and more on request.
/// </summary>
public partial class RunView : UserControl
{
    public RunView()
    {
        InitializeComponent();
        PauseButton.PropertyChanged += OnPauseButtonPropertyChanged;
    }

    /// <summary>
    /// Moves the keyboard focus to the harmless answer while the cancel question is open, otherwise to a button that works.
    /// </summary>
    public void FocusNextAction()
    {
        Button target = KeepRunningButton.IsEffectivelyVisible
            ? KeepRunningButton
            : PauseButton.IsEffectivelyEnabled ? PauseButton : CancelButton;
        target.Focus();
    }

    // The button is disabled until the operation has paused, which takes the keyboard focus away from it.
    private void OnPauseButtonPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsEffectivelyEnabledProperty && PauseButton.IsEffectivelyEnabled &&
            TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
        {
            PauseButton.Focus();
        }
    }
}
