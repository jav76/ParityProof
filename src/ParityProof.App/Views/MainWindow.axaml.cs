using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

public partial class MainWindow : Window
{
    private bool _isDraggingSidebar;
    private bool _isDraggingInspector;
    private Point _dragStartPoint;
    private double _dragStartWidth;
    private bool _closeRequested;
    private bool _hasBackupQuestion;
    private MainViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        // A folder can come or go without a drive event, for example on a network share.
        Activated += OnActivated;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.FilteredItems.CollectionChanged -= OnFilteredItemsChanged;
        }

        _viewModel = DataContext as MainViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.FilteredItems.CollectionChanged += OnFilteredItemsChanged;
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

    private void OnActivated(object? sender, EventArgs e) => _viewModel?.RefreshBackups();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.F)
        {
            TextBox? searchBox = this.FindControl<TextBox>("SearchBox");
            if (searchBox is not null)
            {
                searchBox.Focus();
                searchBox.SelectAll();
                e.Handled = true;
            }
        }
    }

    private async void OnBrowseSourceClicked(object? sender, RoutedEventArgs e)
    {
        IStorageProvider storageProvider = TopLevel.GetTopLevel(this)!.StorageProvider;
        FolderPickerOpenOptions options = new()
        {
            Title = "Select Source Media (SD Card or Folder)",
            AllowMultiple = false
        };

        IReadOnlyList<IStorageFolder> folders = await storageProvider.OpenFolderPickerAsync(options);
        if (folders.Count > 0 && DataContext is MainViewModel vm)
        {
            vm.SourcePath = folders[0].Path.LocalPath;
        }
    }

    private async void OnAddDestinationClicked(object? sender, RoutedEventArgs e)
    {
        IStorageProvider storageProvider = TopLevel.GetTopLevel(this)!.StorageProvider;
        FolderPickerOpenOptions options = new()
        {
            Title = "Select Backup Destination Folder",
            AllowMultiple = false
        };

        IReadOnlyList<IStorageFolder> folders = await storageProvider.OpenFolderPickerAsync(options);
        if (folders.Count > 0 && DataContext is MainViewModel vm)
        {
            string path = folders[0].Path.LocalPath;
            vm.AddDestinationCommand.Execute(path);
        }
    }

    private void OnFilteredItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Reset || _viewModel is null)
        {
            return;
        }

        if (_viewModel.AllItems.Count == 0)
        {
            // The next card starts with its problems at the top, not with a sort order chosen for this one.
            FileList.CollectionView?.SortDescriptions.Clear();
            return;
        }

        // The list keeps its scroll position, which would leave the problems at its top out of sight.
        Dispatcher.UIThread.Post(ScrollToFirstFile, DispatcherPriority.Loaded);
    }

    private void ScrollToFirstFile()
    {
        if (FileList.CollectionView?.Cast<object>().FirstOrDefault() is object first)
        {
            FileList.ScrollIntoView(first, null);
        }
    }

    private void OnClearFilterClicked(object? sender, RoutedEventArgs e)
    {
        // The button hides itself, and the keyboard focus would be lost with it.
        FileList.Focus();
    }

    private void OnDataGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        // Column headers and the empty area below the rows raise this event too.
        DataGridRow? row = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true);
        if (row?.DataContext is MediaItemViewModel item && DataContext is MainViewModel vm)
        {
            vm.InspectDetailsCommand.Execute(item);
        }
    }

    private void OnDataGridSorting(object? sender, DataGridColumnEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            // Sorting clears the selection and then restores it, which would open an inspector the user closed.
            bool wasOpen = vm.IsInspectorOpen;
            Dispatcher.UIThread.Post(() => vm.IsInspectorOpen = wasOpen, DispatcherPriority.Send);
        }
    }

    private void OnSidebarSplitterPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is IInputElement inputElement && DataContext is MainViewModel vm)
        {
            _isDraggingSidebar = true;
            _dragStartPoint = e.GetPosition(this);
            _dragStartWidth = vm.SidebarWidth;
            e.Pointer.Capture(inputElement);
            e.Handled = true;
        }
    }

    private void OnSidebarSplitterPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_isDraggingSidebar && DataContext is MainViewModel vm)
        {
            Point current = e.GetPosition(this);
            double delta = current.X - _dragStartPoint.X;
            vm.SidebarWidth = PanelWidthLimits.LimitSetup(_dragStartWidth + delta, Bounds.Width);
            e.Handled = true;
        }
    }

    private void OnSidebarSplitterPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isDraggingSidebar)
        {
            _isDraggingSidebar = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void OnInspectorSplitterPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is IInputElement inputElement && DataContext is MainViewModel vm)
        {
            _isDraggingInspector = true;
            _dragStartPoint = e.GetPosition(this);
            _dragStartWidth = vm.InspectorWidth;
            e.Pointer.Capture(inputElement);
            e.Handled = true;
        }
    }

    private void OnInspectorSplitterPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_isDraggingInspector && DataContext is MainViewModel vm)
        {
            Point current = e.GetPosition(this);
            double delta = _dragStartPoint.X - current.X;
            vm.InspectorWidth = PanelWidthLimits.LimitInspector(_dragStartWidth + delta, Bounds.Width, vm.SidebarWidth);
            e.Handled = true;
        }
    }

    private void OnInspectorSplitterPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isDraggingInspector)
        {
            _isDraggingInspector = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }
}