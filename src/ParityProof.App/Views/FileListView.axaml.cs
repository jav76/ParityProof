using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

/// <summary>
/// The files of the last check with the details of the selected one. Without files, it says what to do next.
/// </summary>
public partial class FileListView : UserControl
{
    private MainViewModel? _viewModel;

    public FileListView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// The keyboard focus may be lost, because the files it was in are gone or there are none to take it.
    /// </summary>
    public event EventHandler? FocusLost;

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

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsInspectorOpen) && _viewModel?.IsInspectorOpen == false)
        {
            Dispatcher.UIThread.Post(MoveLostFocus, DispatcherPriority.Loaded);
        }
    }

    // The inspector and its edge can have the keyboard focus when they close.
    private void MoveLostFocus()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null && !FileList.Focus())
        {
            FocusLost?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnFilteredItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_viewModel?.FilteredItems.Count > 0 && NoMatchingFiles.IsKeyboardFocusWithin)
        {
            // The message is hidden now, and the focus would be lost with its button.
            FileList.Focus();
        }

        if (e.Action != NotifyCollectionChangedAction.Reset || _viewModel is null)
        {
            return;
        }

        if (_viewModel.AllItems.Count == 0)
        {
            // The next card starts with its problems at the top, not with a sort order chosen for this one.
            FileList.CollectionView?.SortDescriptions.Clear();
            if (_viewModel.IsOperationActive)
            {
                // Not to the files of the result: with large text, that would scroll its verdict out of sight.
                Dispatcher.UIThread.Post(() => FocusLost?.Invoke(this, EventArgs.Empty), DispatcherPriority.Loaded);
            }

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
}
