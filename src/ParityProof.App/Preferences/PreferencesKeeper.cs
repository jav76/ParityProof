using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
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
        new("Size", nameof(MainViewModel.ShowSizeColumn), vm => vm.ShowSizeColumn, (vm, value) => vm.ShowSizeColumn = value),
        new("Status", nameof(MainViewModel.ShowStatusColumn), vm => vm.ShowStatusColumn, (vm, value) => vm.ShowStatusColumn = value),
        new("Backups", nameof(MainViewModel.ShowBackupColumns), vm => vm.ShowBackupColumns, (vm, value) => vm.ShowBackupColumns = value),
        new("Folder", nameof(MainViewModel.ShowFolderColumn), vm => vm.ShowFolderColumn, (vm, value) => vm.ShowFolderColumn = value),
    ];

    // The setup panel comes first, because the limit of the inspector depends on it.
    private static readonly Panel[] _panels =
    [
        new(
            "Setup",
            nameof(MainViewModel.SidebarWidth),
            PanelWidthLimits.MIN_SETUP_WIDTH,
            PanelWidthLimits.MAX_SETUP_WIDTH,
            vm => vm.SidebarWidth,
            (vm, value) => vm.SidebarWidth = value,
            (_, width, windowWidth) => PanelWidthLimits.LimitSetup(width, windowWidth)),
        new(
            "Inspector",
            nameof(MainViewModel.InspectorWidth),
            PanelWidthLimits.MIN_INSPECTOR_WIDTH,
            PanelWidthLimits.MAX_INSPECTOR_WIDTH,
            vm => vm.InspectorWidth,
            (vm, value) => vm.InspectorWidth = value,
            (vm, width, windowWidth) => PanelWidthLimits.LimitInspector(width, windowWidth, vm.SidebarWidth)),
    ];

    private static readonly HashSet<string?> _savedProperties =
    [
        nameof(MainViewModel.TextScale),
        nameof(MainViewModel.Theme),
        nameof(SetupViewModel.SelectedMode),
        nameof(SetupViewModel.SelectedPreset),
        nameof(SetupViewModel.ScanDuplicatesDuringVerification),
        .. _columns.Select(column => column.PropertyName),
        .. _panels.Select(panel => panel.PropertyName),
    ];

    private readonly PreferencesStore _store;
    private readonly MainViewModel _viewModel;
    private readonly WindowPlacementKeeper _placement;
    private readonly DispatcherTimer _saveTimer;
    private readonly AppPreferences _defaults;
    private AppPreferences _lastCaptured;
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
        Action<MainViewModel, double> Set,
        Func<MainViewModel, double, double, double> LimitToWindow);

    public PreferencesKeeper(PreferencesStore store, MainViewModel viewModel, Window window)
    {
        _store = store;
        _viewModel = viewModel;
        _placement = new WindowPlacementKeeper(window);
        _defaults = Capture();
        AppPreferences saved = store.Load();
        Apply(saved);
        _viewModel.Setup.RestoreBackups(saved.Backups ?? []);
        _lastCaptured = Capture();

        _saveTimer = new DispatcherTimer { Interval = _saveDelay };
        _saveTimer.Tick += OnSaveTimerTick;
        _placement.Changed += OnPlacementChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.Setup.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.Setup.BackupsChanged += OnBackupsChanged;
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
        _viewModel.Setup.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.Setup.BackupsChanged -= OnBackupsChanged;
        _viewModel.PreferencesResetRequested -= OnResetRequested;
        SaveInBackground();
        _lastSave.GetAwaiter().GetResult();
        _placement.Dispose();
    }

    private AppPreferences Capture() => new()
    {
        TextScale = _viewModel.TextScale,
        Theme = _viewModel.Theme.ToString(),
        VerificationMode = _viewModel.Setup.SelectedMode.ToString(),
        FileFilter = _fileFilters.FirstOrDefault(filter => filter.Preset == _viewModel.Setup.SelectedPreset).Name,
        ScanForDuplicates = _viewModel.Setup.ScanDuplicatesDuringVerification,
        Columns = _columns.ToDictionary(column => column.Name, column => column.Get(_viewModel)),
        PanelWidths = _panels.ToDictionary(panel => panel.Name, panel => panel.Get(_viewModel)),
        Window = _placement.Current,
        Backups = _viewModel.Setup.SaveBackups(),
    };

    // Leaves everything alone that is missing, unknown or out of range. The backups are not here, because a reset keeps
    // them.
    private void Apply(AppPreferences preferences)
    {
        if (preferences.TextScale is >= MainViewModel.MIN_TEXT_SCALE and <= MainViewModel.MAX_TEXT_SCALE)
        {
            _viewModel.TextScale = preferences.TextScale.Value;
        }

        foreach (ThemeChoice theme in Enum.GetValues<ThemeChoice>())
        {
            if (theme.ToString() == preferences.Theme)
            {
                _viewModel.Theme = theme;
            }
        }

        foreach (VerificationMode mode in Enum.GetValues<VerificationMode>())
        {
            if (mode.ToString() == preferences.VerificationMode)
            {
                _viewModel.Setup.SelectedMode = mode;
            }
        }

        foreach ((string name, FilterPreset preset) in _fileFilters)
        {
            if (name == preferences.FileFilter)
            {
                _viewModel.Setup.SelectedPreset = preset;
            }
        }

        if (preferences.ScanForDuplicates is { } scanForDuplicates)
        {
            _viewModel.Setup.ScanDuplicatesDuringVerification = scanForDuplicates;
        }

        foreach (Column column in _columns)
        {
            if (preferences.Columns?.TryGetValue(column.Name, out bool isVisible) == true)
            {
                column.Set(_viewModel, isVisible);
            }
        }

        double windowWidth = preferences.Window is { } placement
            ? _placement.Restore(placement)
            : _placement.Default.Width!.Value;
        foreach (Panel panel in _panels)
        {
            if (preferences.PanelWidths?.TryGetValue(panel.Name, out double width) == true &&
                width >= panel.MinWidth &&
                width <= panel.MaxWidth)
            {
                // The app starts with the default width in a window of any size, so a saved width can be that wide too.
                double smallest = Math.Min(width, _defaults.PanelWidths![panel.Name]);
                panel.Set(_viewModel, Math.Max(smallest, panel.LimitToWindow(_viewModel, width, windowWidth)));
            }
        }
    }

    private void OnResetRequested(object? sender, EventArgs e)
    {
        Apply(_defaults);

        // Saves every value, because the file can hold one that this version does not know or could not read.
        _lastCaptured = new AppPreferences();
        SaveSoon();
    }

    private void OnBackupsChanged(object? sender, EventArgs e) => SaveSoon();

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
        AppPreferences current = Capture();
        AppPreferences changes = current.ChangesSince(_lastCaptured);
        _lastCaptured = current;
        _lastSave = _lastSave.ContinueWith(_ => _store.Save(changes), TaskScheduler.Default);
    }
}
