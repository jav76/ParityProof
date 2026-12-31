using Avalonia;
using Avalonia.Controls;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

/// <summary>
/// Says if the card can be formatted, why, and what to do next. Shows one strip per backup below that.
/// </summary>
public partial class VerdictView : UserControl
{
    public VerdictView()
    {
        InitializeComponent();
        Strip.PropertyChanged += OnStripPropertyChanged;
    }

    public void FocusRunningOperation() => RunArea.FocusNextAction();

    public void FocusBackupQuestion() => BackupQuestionPanel.FocusFirstAnswer();

    private void OnStripPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ParityStrip.CellCapacityProperty)
        {
            (DataContext as MainViewModel)?.FitCardMap(Strip.CellCapacity);
        }
    }
}
