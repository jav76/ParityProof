using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

public partial class MainWindow : Window
{
    private bool _closeRequested;
    private bool _hasBackupQuestion;
    private MainViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as MainViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.IsOperationActive)
        {
            e.Cancel = true;
            _closeRequested = true;
            vm.RequestCancelCommand.Execute(null);
            return;
        }

        base.OnClosing(e);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel vm)
        {
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.IsOperationActive))
        {
            if (!vm.IsOperationActive && _closeRequested)
            {
                _closeRequested = false;
                Close();
                return;
            }

            Dispatcher.UIThread.Post(() => MoveLostFocus(isNewQuestion: false), DispatcherPriority.Loaded);
        }
        else if (e.PropertyName == nameof(MainViewModel.ShowCancelConfirmation))
        {
            if (!vm.ShowCancelConfirmation && !vm.IsCancelling && vm.IsOperationActive && _closeRequested)
            {
                _closeRequested = false;
            }

            Dispatcher.UIThread.Post(() => MoveLostFocus(isNewQuestion: false), DispatcherPriority.Loaded);
        }
        else if (e.PropertyName == nameof(MainViewModel.BackupQuestion))
        {
            bool isNew = vm.HasBackupQuestion && !_hasBackupQuestion;
            _hasBackupQuestion = vm.HasBackupQuestion;
            Dispatcher.UIThread.Post(() => MoveLostFocus(isNew), DispatcherPriority.Loaded);
        }
    }

    private void OnSetupHandleLostFocus(object? sender, FocusChangedEventArgs e)
    {
        // Larger text or a smaller window can leave the setup with only one width.
        if (!SetupHandle.IsEffectivelyEnabled)
        {
            Dispatcher.UIThread.Post(() => MoveLostFocus(isNewQuestion: false), DispatcherPriority.Loaded);
        }
    }

    private void OnFocusLost(object? sender, EventArgs e) => MoveLostFocus(isNewQuestion: false);

    // A button that starts or ends an operation is hidden or disabled by that, and a question hides itself when it is
    // answered. All of them would lose the keyboard focus. A new question always gets it.
    private void MoveLostFocus(bool isNewQuestion)
    {
        bool isFocusLost = FocusManager?.GetFocusedElement() is null;
        if (_viewModel?.HasBackupQuestion == true)
        {
            if (isNewQuestion || isFocusLost)
            {
                VerdictArea.FocusBackupQuestion();
            }
        }
        else if (isFocusLost && _viewModel?.IsOperationActive == true)
        {
            VerdictArea.FocusRunningOperation();
        }
        else if (isFocusLost)
        {
            CheckButton.Focus();
        }
    }
}
