using Avalonia.Controls;

namespace ParityProof.App.Views;

/// <summary>
/// Asks what to do when a backup is not there and an operation needs it.
/// </summary>
public partial class BackupQuestionView : UserControl
{
    public BackupQuestionView()
    {
        InitializeComponent();
    }

    public void FocusFirstAnswer() => RetryButton.Focus();
}
