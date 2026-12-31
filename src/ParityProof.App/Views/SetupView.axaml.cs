using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

/// <summary>
/// The card, its backups, the check depth and the files to include. Shows each problem below the field it is about.
/// </summary>
public partial class SetupView : UserControl
{
    private SetupViewModel? _setup;

    public SetupView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_setup is not null)
        {
            _setup.ProblemFocusRequested -= OnProblemFocusRequested;
        }

        _setup = DataContext as SetupViewModel;
        if (_setup is not null)
        {
            _setup.ProblemFocusRequested += OnProblemFocusRequested;
        }
    }

    // Later, because the problem takes no room before the next layout, and has to be scrolled into view with its field.
    private void OnProblemFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusProblem, DispatcherPriority.Loaded);

    private void FocusProblem()
    {
        if (_setup?.CardProblem is not null)
        {
            CardBox.Focus();
        }
        else if (_setup?.BackupsProblem is not null)
        {
            AddButton.Focus();
        }
        else
        {
            Backups.GetVisualDescendants().OfType<BackupCard>()
                .FirstOrDefault(card => card.DataContext is BackupDestinationViewModel { Problem: not null })
                ?.FocusProblem();
        }
    }
}
