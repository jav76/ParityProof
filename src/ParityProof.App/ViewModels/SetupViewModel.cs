using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParityProof.App.Preferences;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;
using Serilog;

namespace ParityProof.App.ViewModels;

/// <summary>
/// What to check and how: the card, its backups, the check depth and the files to include. Follows the drives that come
/// and go, and shows each problem next to the field it is about.
/// </summary>
/// <remarks>
/// It knows nothing about results. <see cref="InputsChanged"/> is the only way to tell that they no longer apply.
/// </remarks>
public sealed partial class SetupViewModel : ViewModelBase, IDisposable
{
    private const string CARD_NOT_FOUND = "This folder was not found.";
    private const string NO_BACKUP_TURNED_ON = "Turn on at least one backup first.";

    private static readonly ILogger _logger = AppLogger.ForContext<SetupViewModel>();

    private readonly IDriveDetector _driveDetector;
    private readonly IVolumeIdentifier _volumeIdentifier;
    private readonly IFolderPicker _folderPicker;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly List<BackupDestinationViewModel> _observedDestinations = [];
    private int _destinationSequence;
    private int _cardLookCount;

    // Null until the first look at the folder has ended.
    private bool? _isCardFound;

    /// <remarks>
    /// Create it on the UI thread. Whoever creates the drive detector also starts and disposes it.
    /// </remarks>
    public SetupViewModel(IDriveDetector driveDetector, IVolumeIdentifier volumeIdentifier, IFolderPicker folderPicker)
    {
        _selectedPreset = FilterPresets[0];

        _driveDetector = driveDetector;
        _volumeIdentifier = volumeIdentifier;
        _folderPicker = folderPicker;

        Destinations.CollectionChanged += OnDestinationsCollectionChanged;
        _driveDetector.DriveChanged += OnDriveChanged;
    }

    /// <summary>
    /// Raised inside the change itself, before anything else is told about it, so that no old result can be shown or
    /// exported after it.
    /// </summary>
    public event EventHandler<SetupChange>? InputsChanged;

    /// <summary>
    /// Raised when backups have another name. That is no input of a check, so results stay valid.
    /// </summary>
    public event EventHandler? NamesChanged;

    /// <summary>
    /// Raised when a backup is found, missing, or on another drive than before.
    /// </summary>
    public event EventHandler? AvailabilityChanged;

    /// <summary>
    /// Raised with a message for the user when a drive is connected or removed.
    /// </summary>
    public event EventHandler<string>? DriveNoticed;

    /// <summary>
    /// Raised when a check could not start, so that the view moves the focus to the field with the problem.
    /// </summary>
    public event EventHandler? ProblemFocusRequested;

    /// <summary>
    /// Raised when something changes that is saved about the backups.
    /// </summary>
    internal event EventHandler? BackupsChanged;

    // Most drives answer faster, and a text that is gone at once would only be a flicker.
    internal static TimeSpan SlowDriveDelay { get; } = TimeSpan.FromMilliseconds(500);

    [ObservableProperty]
    private string _sourcePath = string.Empty;

    [ObservableProperty]
    private ObservableCollection<BackupDestinationViewModel> _destinations = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedModeOption))]
    private VerificationMode _selectedMode = VerificationMode.Quick;

    public IReadOnlyList<VerificationModeOption> ModeOptions => VerificationModeOption.All;

    public VerificationModeOption SelectedModeOption => ModeOptions.First(option => option.Mode == SelectedMode);

    [ObservableProperty]
    private bool _scanDuplicatesDuringVerification;

    [ObservableProperty]
    private ObservableCollection<FilterPreset> _filterPresets =
    [
        FilterPreset.PhotosOnly,
        FilterPreset.PhotosAndVideos,
        FilterPreset.AllCameraMediaWithSidecars
    ];

    [ObservableProperty]
    private FilterPreset _selectedPreset;

    /// <summary>
    /// An operation uses the setup, so the user cannot change it.
    /// </summary>
    [ObservableProperty]
    private bool _isInUse;

    /// <summary>
    /// What is wrong with the card, or null.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SetupSteps))]
    private string? _cardProblem;

    /// <summary>
    /// What is wrong with the list of backups or with the folder that could not be added to it, or null. A problem with
    /// one backup of the list is in <see cref="BackupDestinationViewModel.Problem"/>.
    /// </summary>
    [ObservableProperty]
    private string? _backupsProblem;

    public SetupInputs Inputs => new(
        SourcePath?.Trim() ?? string.Empty,
        NameBackups(Destinations),
        SelectedMode,
        SelectedPreset,
        ScanDuplicatesDuringVerification);

    /// <summary>
    /// Tells if the folder of the card is there. Can take minutes to answer.
    /// </summary>
    internal Func<string, bool> DoesCardFolderExist { get; set; } = Directory.Exists;

    /// <summary>
    /// The look at the folder of the card that began last.
    /// </summary>
    internal Task LatestCardLook { get; private set; } = Task.CompletedTask;

    public IReadOnlyList<SetupStep> SetupSteps
    {
        get
        {
            // Once a check was refused, the field of the card already says that it is missing.
            string card = (string.IsNullOrWhiteSpace(SourcePath), _isCardFound, CardProblem) switch
            {
                (true, _, _) or (_, false, not null) => "Insert it, or browse to its folder.",
                (_, false, _) => CARD_NOT_FOUND,
                _ => SourcePath
            };
            string backups = string.Join(", ", Inputs.Backups.Where(backup => backup.IsEnabled).Select(backup => backup.Name));
            return
            [
                new SetupStep(1, "Choose the card", card, IsDone: _isCardFound == true),
                new SetupStep(
                    2,
                    "Add your backups",
                    backups.Length > 0 ? backups : "Choose the folder on each drive that should hold the same files.",
                    backups.Length > 0),
                new SetupStep(
                    3,
                    "Check the backups",
                    "Press Check backups. This only reads: nothing changes on the card or the backups.",
                    IsDone: false)
            ];
        }
    }

    partial void OnSourcePathChanged(string value)
    {
        RaiseInputsChanged("Source path changed", SetupChangeKind.CardPath);
        ClearProblems();
        _isCardFound = null;
        OnPropertyChanged(nameof(SetupSteps));
        LookForCard();
    }

    partial void OnSelectedModeChanged(VerificationMode value) => RaiseInputsChanged("Verification mode changed");

    partial void OnSelectedPresetChanged(FilterPreset value) => RaiseInputsChanged("Filter preset changed");

    private void RaiseInputsChanged(
        string reason,
        SetupChangeKind kind = SetupChangeKind.Any,
        BackupDestinationViewModel? backup = null) =>
        InputsChanged?.Invoke(this, new SetupChange(reason, kind, backup));

    // Without concurrent executions, the button would be disabled while the dialog is open, and lose the keyboard focus.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task BrowseForCardAsync()
    {
        if (await _folderPicker.PickFolderAsync("Select Source Media (SD Card or Folder)") is { } path)
        {
            SourcePath = path;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task BrowseForBackupAsync()
    {
        if (await _folderPicker.PickFolderAsync("Select Backup Destination Folder") is { } path)
        {
            AddDestination(path);
        }
    }

    public void AddDestination(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string trimmed = path.Trim();
        BackupsProblem = FindProblemWithNewBackup(trimmed);
        if (BackupsProblem is null)
        {
            AddBackup(trimmed, name: string.Empty, isEnabled: true, volumeId: null);
        }
    }

    [RelayCommand]
    private void RemoveDestination(BackupDestinationViewModel dest)
    {
        Destinations.Remove(dest);
    }

    private string? FindProblemWithNewBackup(string path)
    {
        if (!FolderRules.CanUseTogether(SourcePath, path, out string problem))
        {
            return problem;
        }

        string canonicalPath;
        try
        {
            canonicalPath = FolderRules.Canonicalize(path);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to resolve full path for destination {Path}", path);
            return FolderRules.DescribeInvalidPath(ex);
        }

        if (HasBackupAt(canonicalPath))
        {
            return "This folder is already one of your backups.";
        }

        // The same files would count as two backups, although there is only one copy of them. Paths that differ only in case
        // count as the same folder, as in HasBackupAt: on many drives they are, also on Linux.
        if (Destinations.FirstOrDefault(backup => FolderRules.IsSameOrInside(path, backup.RootPath)) is { } outer)
        {
            return $"This folder is inside the backup {GetDistinctName(outer)}, so it would not be a second copy. " +
                "Choose a folder on another drive.";
        }

        return Destinations.FirstOrDefault(backup => FolderRules.IsSameOrInside(backup.RootPath, path)) is { } inner
            ? $"The backup {GetDistinctName(inner)} is inside this folder, so it would not be a second copy. " +
                $"Remove {GetDistinctName(inner)} first if you want to use this folder."
            : null;
    }

    private bool HasBackupAt(string canonicalPath) => Destinations.Any(backup =>
        FolderRules.TryCanonicalize(backup.RootPath, out string existingPath) &&
        string.Equals(existingPath, canonicalPath, StringComparison.OrdinalIgnoreCase));

    private void AddBackup(string path, string name, bool isEnabled, string? volumeId)
    {
        string id;
        do
        {
            id = $"dest_{++_destinationSequence}";
        }
        while (Destinations.Any(backup => string.Equals(backup.Id, id, StringComparison.OrdinalIgnoreCase)));

        Destinations.Add(new BackupDestinationViewModel(
            id,
            name.Length > 0 ? name : BackupDestinationViewModel.GetFolderName(path),
            path,
            isEnabled)
        {
            VolumeId = volumeId
        });
    }

    private void OnDestinationsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Resubscribe from the live collection: a Reset (Clear) event carries no OldItems to unsubscribe.
        foreach (BackupDestinationViewModel dest in _observedDestinations)
        {
            dest.PropertyChanged -= OnDestinationPropertyChanged;
        }

        _observedDestinations.Clear();
        _observedDestinations.AddRange(Destinations);

        foreach (BackupDestinationViewModel dest in _observedDestinations)
        {
            dest.PropertyChanged += OnDestinationPropertyChanged;
        }

        RaiseInputsChanged("Backup destinations changed");
        BackupsProblem = null;
        OnPropertyChanged(nameof(SetupSteps));
        ReadBackups(e.NewItems?.OfType<BackupDestinationViewModel>() ?? []);
        BackupsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnDestinationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        BackupDestinationViewModel backup = (BackupDestinationViewModel)sender!;
        if (e.PropertyName is nameof(BackupDestinationViewModel.IsEnabled) or
            nameof(BackupDestinationViewModel.RootPath))
        {
            RaiseInputsChanged("Backup destination settings changed");
            BackupsProblem = null;
            backup.Problem = null;
        }

        switch (e.PropertyName)
        {
            case nameof(BackupDestinationViewModel.Availability):
                // While a slow drive has not answered, nobody knows if anything is different.
                if (!backup.IsChecking && HasConflictWithCard(backup))
                {
                    backup.Problem = FindConflictWithCard(backup);
                }

                AvailabilityChanged?.Invoke(this, EventArgs.Empty);
                return;
            case nameof(BackupDestinationViewModel.RootPath):
                ReadBackups([backup]);
                break;
            case nameof(BackupDestinationViewModel.Name):
                NamesChanged?.Invoke(this, EventArgs.Empty);
                OnPropertyChanged(nameof(SetupSteps));
                break;
            case nameof(BackupDestinationViewModel.IsEnabled):
                OnPropertyChanged(nameof(SetupSteps));
                break;
        }

        if (e.PropertyName is nameof(BackupDestinationViewModel.IsEnabled) or nameof(BackupDestinationViewModel.RootPath) or
            nameof(BackupDestinationViewModel.Name) or nameof(BackupDestinationViewModel.VolumeId))
        {
            BackupsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal Dictionary<string, SavedBackup> SaveBackups()
    {
        Dictionary<string, SavedBackup> saved = new(BackupPathComparer.Instance);
        foreach (BackupDestinationViewModel backup in Destinations)
        {
            saved.TryAdd(Path.TrimEndingDirectorySeparator(backup.RootPath), new SavedBackup
            {
                Name = backup.Name,
                IsEnabled = backup.IsEnabled,
                VolumeId = backup.VolumeId
            });
        }

        return saved;
    }

    /// <summary>
    /// Adds the backups of an earlier session. Whether they are there is found out in the background.
    /// </summary>
    internal void RestoreBackups(IReadOnlyDictionary<string, SavedBackup> backups)
    {
        foreach ((string path, SavedBackup saved) in backups)
        {
            // A relative path would mean another folder each time the app starts from somewhere else.
            if (!Path.IsPathFullyQualified(path) || !FolderRules.TryCanonicalize(path, out string canonicalPath) ||
                HasBackupAt(canonicalPath))
            {
                _logger.Warning("Ignoring the saved backup {Path}", path);
                continue;
            }

            string name = BackupDestinationViewModel.CleanName(saved.Name);
            AddBackup(path, name, saved.IsEnabled ?? true, saved.VolumeId);
        }
    }

    internal string GetDistinctName(BackupDestinationViewModel backup) =>
        Inputs.Backups.FirstOrDefault(named => named.Id == backup.Id)?.Name ?? backup.Name;

    /// <summary>
    /// Gives the backups the names for the verdict and the reports.
    /// </summary>
    internal static IReadOnlyList<BackupDestination> NameBackups(IEnumerable<BackupDestinationViewModel> backups) =>
        BackupNames.MakeDistinct(backups.Select(backup => backup.ToModel()).ToList());

    /// <summary>
    /// Tells if a check can start. If not, shows why next to the field to correct.
    /// </summary>
    internal bool CanCheck()
    {
        ClearProblems();
        if (!CanUseCard() || !HasAnyBackup() || !AreSeparateFromCard(Destinations.Where(backup => backup.IsEnabled)))
        {
            return false;
        }

        SourcePath = Inputs.CardPath;
        return true;
    }

    /// <summary>
    /// Tells if a duplicate scan can start. If not, shows why next to the field to correct.
    /// </summary>
    internal bool CanScanForDuplicates()
    {
        ClearProblems();
        return CanUseCard() && HasAnyBackup() && RequireBackups(Destinations.Any(backup => backup.IsEnabled), NO_BACKUP_TURNED_ON);
    }

    /// <summary>
    /// Tells if a copy to these backups can start. If not, shows why next to the field to correct.
    /// </summary>
    internal bool CanCopyTo(IReadOnlyList<BackupDestinationViewModel> backups)
    {
        ClearProblems();
        return RequireBackups(backups.Count > 0, NO_BACKUP_TURNED_ON) && AreSeparateFromCard(backups);
    }

    /// <summary>
    /// Asks the view to move the focus to the problem that kept a check from starting, if there is one.
    /// </summary>
    internal void GoToProblem()
    {
        if (CardProblem is not null || BackupsProblem is not null || Destinations.Any(backup => backup.Problem is not null))
        {
            ProblemFocusRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ClearProblems()
    {
        CardProblem = null;
        BackupsProblem = null;
        foreach (BackupDestinationViewModel backup in Destinations)
        {
            backup.Problem = null;
        }
    }

    private bool CanUseCard()
    {
        string card = Inputs.CardPath;
        if (card.Length == 0)
        {
            CardProblem = "Choose the card or its folder first.";
        }
        else if (FolderRules.IsOutOfFlatpakReach(card, out string problem))
        {
            CardProblem = problem;
        }
        else if (!Directory.Exists(card))
        {
            RaiseInputsChanged("Source directory not found");
            _isCardFound = false;
            CardProblem = CARD_NOT_FOUND;
        }

        return CardProblem is null;
    }

    private bool HasAnyBackup() => RequireBackups(Destinations.Count > 0, "Add at least one backup first.");

    private bool RequireBackups(bool isMet, string problem)
    {
        BackupsProblem = isMet ? null : problem;
        return isMet;
    }

    private bool AreSeparateFromCard(IEnumerable<BackupDestinationViewModel> backups)
    {
        foreach (BackupDestinationViewModel backup in backups)
        {
            backup.Problem = FindConflictWithCard(backup);
            if (backup.Problem is not null)
            {
                return false;
            }
        }

        return true;
    }

    private string? FindConflictWithCard(BackupDestinationViewModel backup)
    {
        if (FolderRules.AreSeparate(SourcePath, backup.RootPath, out string problem))
        {
            return null;
        }

        return backup.Availability is BackupAvailability.NotConnected or BackupAvailability.DifferentDrive
            ? $"{backup.Name} is not connected, and the card is at its path now. Clear the checkbox of {backup.Name} " +
                "to check the card without it."
            : problem;
    }

    // The other problem of a backup is that Flatpak blocks its folder. That has nothing to do with the card.
    private static bool HasConflictWithCard(BackupDestinationViewModel backup) =>
        backup.Problem is not null && backup.Problem != backup.BlockedReason;

    private void ClearConflictsWithCard()
    {
        foreach (BackupDestinationViewModel backup in Destinations.Where(HasConflictWithCard))
        {
            backup.Problem = null;
        }
    }

    /// <summary>
    /// Warns about each backup that has no room for this many bytes.
    /// </summary>
    internal void CheckRequiredSpace(long requiredBytes)
    {
        foreach (BackupDestinationViewModel backup in Destinations)
        {
            backup.CheckRequiredSpace(requiredBytes);
        }
    }

    private void OnDriveChanged(object? sender, DriveNotificationEventArgs e)
    {
        _dispatcher.Post(() => ApplyDriveNotification(e));
    }

    private void ApplyDriveNotification(DriveNotificationEventArgs e)
    {
        // A card swapped at the same mount path keeps SourcePath unchanged, so the drive event itself
        // must retire any verdict (finished or in flight) for media on that drive.
        bool affectsCard = FolderRules.IsSameOrInside(SourcePath, e.DrivePath);
        List<BackupDestinationViewModel> affectedBackups = Destinations
            .Where(backup => FolderRules.IsSameOrInside(backup.RootPath, e.DrivePath))
            .ToList();

        if (e.EventType == DriveEventType.Inserted)
        {
            if (affectsCard)
            {
                RaiseInputsChanged("Source drive was remounted");
            }

            // The drive of a backup must not become the card, or its photos would be compared with themselves.
            if (string.IsNullOrEmpty(SourcePath) && affectedBackups.Count == 0)
            {
                SourcePath = e.DrivePath;
            }

            DriveNoticed?.Invoke(this, $"Removable media detected: {e.VolumeLabel} ({e.DrivePath})");
        }
        else if (e.EventType == DriveEventType.Removed)
        {
            if (affectsCard)
            {
                RaiseInputsChanged("Source drive was removed");
                ClearConflictsWithCard();
            }

            // A folder dialog can return the path with a separator at its end.
            if (string.Equals(
                Path.TrimEndingDirectorySeparator(SourcePath ?? string.Empty),
                Path.TrimEndingDirectorySeparator(e.DrivePath),
                StringComparison.OrdinalIgnoreCase))
            {
                SourcePath = string.Empty;
            }

            DriveNoticed?.Invoke(this, $"Drive removed: {e.DrivePath}");
        }

        foreach (BackupDestinationViewModel backup in affectedBackups)
        {
            ReportConnection(backup, e.EventType == DriveEventType.Removed ? "was disconnected" : "was connected again");
        }

        // Also while an operation runs, because the drive can be one that it does not use.
        LookForCard();
        ReadBackups();
    }

    /// <summary>
    /// Looks again whether the card and the backups are there. Call it when something outside the app can have changed that.
    /// </summary>
    internal void RefreshBackups()
    {
        if (!IsInUse)
        {
            // As for the backups, not again while the last look has no answer. It could wait for a server for minutes.
            if (LatestCardLook.IsCompleted)
            {
                LookForCard();
            }

            ReadBackups(Destinations.Where(backup => !backup.IsBeingRead));
        }
    }

    /// <summary>
    /// Looks at the backups and returns when the newest look at each of them is shown.
    /// </summary>
    internal async Task LookAtAsync(IReadOnlyList<BackupDestinationViewModel> backups)
    {
        ReadBackups(backups);

        // A drive event starts a newer look at every backup. Then the answer of the older one is not shown, and what the
        // backup says is from before.
        do
        {
            await Task.WhenAll(backups.Select(backup => backup.LatestReading)).ConfigureAwait(true);
        }
        while (backups.Any(backup => backup.IsBeingRead));
    }

    /// <summary>
    /// Looks at every backup in the background.
    /// </summary>
    internal void ReadBackups() => ReadBackups(Destinations);

    private void ReadBackups(IEnumerable<BackupDestinationViewModel> backups)
    {
        foreach (BackupDestinationViewModel backup in backups.ToList())
        {
            backup.LatestReading = ReadBackupAsync(backup);
        }
    }

    private async Task ReadBackupAsync(BackupDestinationViewModel backup)
    {
        int reading = backup.BeginReading();
        string path = backup.RootPath;

        // Its own thread, because a server that is switched off can keep it waiting for minutes.
        Task<(BackupFolder Folder, string Problem)> read = Task.Factory.StartNew(
            () =>
            {
                bool isBlocked = FolderRules.IsOutOfFlatpakReach(path, out string problem);
                BackupFolder folder = isBlocked ? BackupFolder.NotConnected : BackupFolder.Read(path, _volumeIdentifier);
                return (folder, problem);
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        if (await Task.WhenAny(read, Task.Delay(SlowDriveDelay)).ConfigureAwait(true) != read && backup.IsLatestReading(reading))
        {
            backup.Availability = BackupAvailability.Checking;
        }

        // Always later: whoever asked for the look can still be in the middle of an operation.
        (BackupFolder folder, string problem) = await read.ConfigureAwait(
            ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.ForceYielding);
        if (backup.IsLatestReading(reading))
        {
            backup.Show(folder, problem);
            if (backup.Availability != BackupAvailability.Connected)
            {
                ReportConnection(backup, backup.IsDifferentDrive ? "is on a different drive now" : "was disconnected");
            }
        }
    }

    // The files on the backup can have changed while it was away, so results do not come back with it.
    private void ReportConnection(BackupDestinationViewModel backup, string change) =>
        RaiseInputsChanged($"{GetDistinctName(backup)} {change}", SetupChangeKind.BackupConnection, backup);

    private void LookForCard() => LatestCardLook = LookForCardAsync();

    private async Task LookForCardAsync()
    {
        int look = ++_cardLookCount;
        string path = Inputs.CardPath;

        // Its own thread, because a server that is switched off can keep it waiting for minutes.
        bool isFound = await Task.Factory.StartNew(
            () => DoesCardFolderExist(path),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).ConfigureAwait(
                ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.ForceYielding);
        if (look != _cardLookCount)
        {
            return;
        }

        // Another card can be in its place when it is back, so results do not come back with it.
        if (!isFound)
        {
            RaiseInputsChanged("The card was disconnected", SetupChangeKind.CardNotFound);
        }
        else if (CardProblem == CARD_NOT_FOUND)
        {
            CardProblem = null;
        }

        if (isFound != _isCardFound)
        {
            _isCardFound = isFound;
            OnPropertyChanged(nameof(SetupSteps));
            if (!isFound)
            {
                ClearConflictsWithCard();
            }
        }
    }

    public void Dispose()
    {
        _driveDetector.DriveChanged -= OnDriveChanged;
    }
}
