using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.App.Preferences;

/// <summary>
/// Restores the saved preferences and saves them again after each change. Create it on the UI thread, before the window
/// is shown, and dispose it before the view model.
/// </summary>
internal sealed class PreferencesKeeper : IDisposable
{
    private static readonly TimeSpan _saveDelay = TimeSpan.FromMilliseconds(500);

    private static readonly (string Name, FilterPreset Preset)[] _fileFilters =
    [
        ("PhotosOnly", FilterPreset.PhotosOnly),
        ("PhotosAndVideos", FilterPreset.PhotosAndVideos),
        ("AllCameraMediaWithSidecars", FilterPreset.AllCameraMediaWithSidecars),
    ];

    private static readonly Column[] _columns =
    [
        new("Type", nameof(MainViewModel.ShowTypeColumn), vm => vm.ShowTypeColumn, (vm, value) => vm.ShowTypeColumn = value),
        new("File", nameof(MainViewModel.ShowFileColumn), vm => vm.ShowFileColumn, (vm, value) => vm.ShowFileColumn = value),
        new("Format", nameof(MainViewModel.ShowFormatColumn), vm => vm.ShowFormatColumn, (vm, value) => vm.ShowFormatColumn = value),
        new("Size", nameof(MainViewModel.ShowSizeColumn), vm => vm.ShowSizeColumn, (vm, value) => vm.ShowSizeColumn = value),
        new("Status", nameof(MainViewModel.ShowStatusColumn), vm => vm.ShowStatusColumn, (vm, value) => vm.ShowStatusColumn = value),
        new("Destinations", nameof(MainViewModel.ShowDestinationsColumn), vm => vm.ShowDestinationsColumn, (vm, value) => vm.ShowDestinationsColumn = value),
        new("RelativePath", nameof(MainViewModel.ShowRelativePathColumn), vm => vm.ShowRelativePathColumn, (vm, value) => vm.ShowRelativePathColumn = value),
    ];

    // The limits are those of the splitters in MainWindow.
    private static readonly Panel[] _panels =
    [
        new("Setup", nameof(MainViewModel.SidebarWidth), 240, 500, vm => vm.SidebarWidth, (vm, value) => vm.SidebarWidth = value),
        new("Inspector", nameof(MainViewModel.InspectorWidth), 280, 600, vm => vm.InspectorWidth, (vm, value) => vm.InspectorWidth = value),
    ];

    private static readonly HashSet<string?> _savedProperties =
    [
        nameof(MainViewModel.TextScale),
        nameof(MainViewModel.SelectedMode),
        nameof(MainViewModel.SelectedPreset),
        nameof(MainViewModel.ScanDuplicatesDuringVerification),
        .. _columns.Select(column => column.PropertyName),
        .. _panels.Select(panel => panel.PropertyName),
    ];

    private readonly PreferencesStore _store;
    private readonly MainViewModel _viewModel;
    private readonly WindowPlacementKeeper _placement;
    private readonly DispatcherTimer _saveTimer;
    private readonly AppPreferences _loaded;
    private readonly AppPreferences _defaults;
    private Task _lastSave = Task.CompletedTask;

    private sealed record Column(
        string Name,
        string PropertyName,
        Func<MainViewModel, bool> Get,
        Action<MainViewModel, bool> Set);

    private sealed record Panel(
        string Name,
        string PropertyName,
        double MinWidth,
        double MaxWidth,
        Func<MainViewModel, double> Get,
        Action<MainViewModel, double> Set);

    public PreferencesKeeper(PreferencesStore store, MainViewModel viewModel, Window window)
    {
        _store = store;
        _viewModel = viewModel;
        _placement = new WindowPlacementKeeper(window);
        _loaded = store.Load();
        _defaults = Capture();
        Apply(_loaded);

        _saveTimer = new DispatcherTimer { Interval = _saveDelay };
        _saveTimer.Tick += OnSaveTimerTick;
        _placement.Changed += OnPlacementChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.PreferencesResetRequested += OnResetRequested;
    }

    /// <summary>
    /// Saves the last changes and returns when they are stored.
    /// </summary>
    public void Dispose()
    {
        _saveTimer.Stop();
        _placement.Changed -= OnPlacementChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PreferencesResetRequested -= OnResetRequested;
        SaveInBackground();
        _lastSave.GetAwaiter().GetResult();
        _placement.Dispose();
    }

    private AppPreferences Capture() => _loaded with
    {
        TextScale = _viewModel.TextScale,
        VerificationMode = _viewModel.SelectedMode.ToString(),
        FileFilter = _fileFilters.FirstOrDefault(filter => filter.Preset == _viewModel.SelectedPreset).Name,
        ScanForDuplicates = _viewModel.ScanDuplicatesDuringVerification,
        Columns = _columns.ToDictionary(column => column.Name, column => column.Get(_viewModel)),
        PanelWidths = _panels.ToDictionary(panel => panel.Name, panel => panel.Get(_viewModel)),
        Window = _placement.Current,
    };

    // Leaves everything alone that is missing, unknown or out of range.
    private void Apply(AppPreferences preferences)
    {
        if (preferences.TextScale is >= MainViewModel.MIN_TEXT_SCALE and <= MainViewModel.MAX_TEXT_SCALE)
        {
            _viewModel.TextScale = preferences.TextScale.Value;
        }

        foreach (VerificationMode mode in Enum.GetValues<VerificationMode>())
        {
            if (mode.ToString() == preferences.VerificationMode)
            {
                _viewModel.SelectedMode = mode;
            }
        }

        foreach ((string name, FilterPreset preset) in _fileFilters)
        {
            if (name == preferences.FileFilter)
            {
                _viewModel.SelectedPreset = preset;
            }
        }

        if (preferences.ScanForDuplicates is { } scanForDuplicates)
        {
            _viewModel.ScanDuplicatesDuringVerification = scanForDuplicates;
        }

        foreach (Column column in _columns)
        {
            if (preferences.Columns?.TryGetValue(column.Name, out bool isVisible) == true)
            {
                column.Set(_viewModel, isVisible);
            }
        }

        foreach (Panel panel in _panels)
        {
            if (preferences.PanelWidths?.TryGetValue(panel.Name, out double width) == true &&
                width >= panel.MinWidth &&
                width <= panel.MaxWidth)
            {
                panel.Set(_viewModel, width);
            }
        }

        if (preferences.Window is { } placement)
        {
            _placement.Restore(placement);
        }
    }

    private void OnResetRequested(object? sender, EventArgs e) => Apply(_defaults);

    private void OnPlacementChanged(object? sender, EventArgs e) => SaveSoon();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_savedProperties.Contains(e.PropertyName))
        {
            SaveSoon();
        }
    }

    private void SaveSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnSaveTimerTick(object? sender, EventArgs e)
    {
        _saveTimer.Stop();
        SaveInBackground();
    }

    // One after the other, so that an older save cannot overwrite a newer one.
    private void SaveInBackground()
    {
        AppPreferences preferences = Capture();
        _lastSave = _lastSave.ContinueWith(_ => _store.Save(preferences), TaskScheduler.Default);
    }
}
