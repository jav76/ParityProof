using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

/// <summary>
/// One backup in the setup: its name, folder, free space, and whether it is there.
/// </summary>
public partial class BackupCard : UserControl
{
    public BackupCard()
    {
        InitializeComponent();
        NameBox.LostFocus += OnNameBoxLostFocus;
    }

    public void FocusProblem()
    {
        UseBox.Focus();

        // The focus shows only the checkbox, and the problem is below it.
        this.BringIntoView();
    }

    private void OnRenameClicked(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(
        () =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        },
        DispatcherPriority.Loaded);

    private void OnNameBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        (DataContext as BackupDestinationViewModel)?.ApplyNewNameCommand.Execute(null);

        // The box is hidden after Enter and Escape, and the keyboard focus would be lost with it.
        Dispatcher.UIThread.Post(
            () =>
            {
                if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
                {
                    RenameButton.Focus();
                }
            },
            DispatcherPriority.Loaded);
    }
}
