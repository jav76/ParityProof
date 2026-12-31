using System;
using Avalonia.Controls;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Views;

/// <summary>
/// The tabs above the files, with the search, the columns and the button for the inspector.
/// </summary>
public partial class FileToolbarView : UserControl
{
    private MainViewModel? _viewModel;

    public FileToolbarView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.SearchFocusRequested -= OnSearchFocusRequested;
        }

        _viewModel = DataContext as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.SearchFocusRequested += OnSearchFocusRequested;
        }
    }

    private void OnSearchFocusRequested(object? sender, EventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
