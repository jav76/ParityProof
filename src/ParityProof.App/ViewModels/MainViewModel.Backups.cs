using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParityProof.App.Operations;
using ParityProof.App.Preferences;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Remembers the backups and makes sure that a backup that cannot be used is never passed over in silence.
/// </summary>
public sealed partial class MainViewModel
{
    // Most drives answer faster, and a text that is gone at once would only be a flicker.
    private static readonly TimeSpan _slowDriveDelay = TimeSpan.FromMilliseconds(500);

    private readonly IVolumeIdentifier _volumeIdentifier;

    // The backups that the shown results or the active operation are about.
    private readonly HashSet<string> _usedBackupIds = [];

    // The active operation has not run, because a backup cannot be used.
    private bool _isOperationRefused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupQuestion))]
    private BackupQuestion? _backupQuestion;

    public bool HasBackupQuestion => BackupQuestion is not null;

    /// <summary>
    /// Raised when something changes that is saved about the backups.
    /// </summary>
    internal event EventHandler? BackupsChanged;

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
            if (!Path.IsPathFullyQualified(path) || !TryCanonicalizePath(path, out string canonicalPath) || HasBackupAt(canonicalPath))
            {
                _logger.Warning("Ignoring the saved backup {Path}", path);
                continue;
            }

            string name = BackupDestinationViewModel.CleanName(saved.Name);
            AddBackup(path, name, saved.IsEnabled ?? true, saved.VolumeId);
        }
    }

    /// <summary>
    /// Looks again whether the card and the backups are there. Call it when something outside the app can have changed that.
    /// </summary>
    internal void RefreshBackups()
    {
        if (!IsOperationActive)
        {
            // As for the backups, not again while the last look has no answer. It could wait for a server for minutes.
            if (LatestCardLook.IsCompleted)
            {
                LookForCard();
            }

            ReadBackups(Destinations.Where(backup => !backup.IsBeingRead));
        }
    }

    private void ReadBackups(IEnumerable<BackupDestinationViewModel> backups)
    {
        foreach (BackupDestinationViewModel backup in backups.ToList())
        {
            backup.LatestReading = ReadBackupAsync(backup);
        }
    }

    private bool HasBackupAt(string canonicalPath) => Destinations.Any(backup =>
        TryCanonicalizePath(backup.RootPath, out string existingPath) &&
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

    private void UpdateBackupQuestion()
    {
        if (BackupQuestion is not { } question || IsOperationActive)
        {
            return;
        }

        if (question.Backups.All(CanContinue))
        {
            // The user has asked for the operation already, so connecting the right drive is all that was left to do.
            _ = StartAgainAsync(question, question.TurnedOff);
        }
        else if (question.IsAboutADifferentDrive && question.Backups[0].Availability == BackupAvailability.NotConnected &&
            !GetWantedBackups(question.TurnedOff).Any(backup => backup.IsChecking))
        {
            // There is no drive to use anymore. While another backup has not answered, nobody knows if it is there.
            BackupQuestion updated = AskAbout(GetWantedBackups(question.TurnedOff), question.TurnedOff, question.Start);
            BackupQuestion = question.IsAboutARefusedCopy ? AskToCheckInsteadOfCopying(updated) : updated;
        }

        bool CanContinue(BackupDestinationViewModel backup) =>
            backup.Availability == BackupAvailability.Connected ||
            (backup.IsDifferentDrive && !question.IsAboutADifferentDrive);
    }

    private async Task ReadBackupAsync(BackupDestinationViewModel backup)
    {
        int reading = backup.BeginReading();
        string path = backup.RootPath;

        // Its own thread, because a server that is switched off can keep it waiting for minutes.
        Task<(BackupFolder Folder, string Problem)> read = Task.Factory.StartNew(
            () =>
            {
                bool isBlocked = IsOutOfFlatpakReach(path, out string problem);
                BackupFolder folder = isBlocked ? BackupFolder.NotConnected : BackupFolder.Read(path, _volumeIdentifier);
                return (folder, problem);
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        if (await Task.WhenAny(read, Task.Delay(_slowDriveDelay)).ConfigureAwait(true) != read && backup.IsLatestReading(reading))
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
                RetireResultsOf(backup, backup.IsDifferentDrive ? "is on a different drive now" : "was disconnected");
            }
        }
    }

    // The files on the backup can have changed while it was away, so the results do not come back with it.
    private void RetireResultsOf(BackupDestinationViewModel backup, string change)
    {
        if (_usedBackupIds.Remove(backup.Id))
        {
            InvalidateVerificationResults($"{GetDistinctName(backup)} {change}");
        }
    }

    private void ApplyDriveNotificationToBackups(DriveNotificationEventArgs e)
    {
        foreach (BackupDestinationViewModel backup in Destinations.Where(backup => IsSameOrUnderPath(backup.RootPath, e.DrivePath)))
        {
            RetireResultsOf(backup, e.EventType == DriveEventType.Removed ? "was disconnected" : "was connected again");
        }

        // Also while an operation runs, because the drive can be one that it does not use.
        LookForCard();
        ReadBackups(Destinations);
    }

    /// <summary>
    /// Finds out in the background which backups the operation can use. Returns null after telling the user why it
    /// cannot start. Nothing may be read from a backup or written to it before this has returned.
    /// </summary>
    /// <param name="turnedOff">The IDs of the backups that the user turned off for this run.</param>
    /// <param name="start">Starts the operation again. Gets the IDs of all backups that are turned off for this run.</param>
    private async Task<BackupCoverage?> PrepareBackupsAsync(
        OperationRun run,
        IReadOnlyList<string> turnedOff,
        Func<IReadOnlyList<string>, Task> start)
    {
        _isOperationRefused = false;
        List<BackupDestinationViewModel> all = Destinations.ToList();
        List<BackupDestinationViewModel> wanted = GetWantedBackups(turnedOff);

        // The start of the operation takes away the last message and question. A drive that answers at once must not
        // bring up a new one before that.
        await Task.Yield();
        ReadBackups(wanted);

        // A drive event starts a newer look at every backup. Then the answer of the older one is not shown, and what the
        // backup says is from before.
        do
        {
            await Task.WhenAll(wanted.Select(backup => backup.LatestReading)).ConfigureAwait(true);
        }
        while (wanted.Any(backup => backup.IsBeingRead));

        if (run.IsCancelRequested)
        {
            return null;
        }

        if (wanted.FirstOrDefault(backup => backup.BlockedReason.Length > 0) is { } blocked)
        {
            _isOperationRefused = true;
            ShowInputProblem(blocked.BlockedReason);
            return null;
        }

        if (wanted.Any(backup => backup.Availability != BackupAvailability.Connected))
        {
            _isOperationRefused = true;
            BackupQuestion = AskAbout(wanted, turnedOff, start);
            return null;
        }

        IReadOnlyList<BackupDestination> named = BackupNames.MakeDistinct(all.Select(backup => backup.ToModel()).ToList());
        _usedBackupIds.UnionWith(wanted.Select(backup => backup.Id));
        return new BackupCoverage(
            named.Where(backup => backup.IsEnabled && !turnedOff.Contains(backup.Id)).ToList(),
            named.Where(backup => backup.IsEnabled && turnedOff.Contains(backup.Id)).ToList(),
            named.Where(backup => !backup.IsEnabled).ToList());
    }

    /// <summary>
    /// Waits for <see cref="PrepareBackupsAsync"/> in the background, where a cancel ends the wait at once.
    /// </summary>
    private static async Task<BackupCoverage?> WaitForBackupsAsync(Task<BackupCoverage?> preparation, OperationStep step)
    {
        if (await Task.WhenAny(preparation, Task.Delay(_slowDriveDelay, step.CancellationToken)).ConfigureAwait(false) != preparation)
        {
            step.Report<string>(phase => new OperationProgress(Phase: phase)).Report("Checking if the backups are connected...");
        }

        return await preparation.WaitAsync(step.CancellationToken).ConfigureAwait(false);
    }

    private List<BackupDestinationViewModel> GetWantedBackups(IReadOnlyList<string> turnedOff) =>
        Destinations.Where(backup => backup.IsEnabled && !turnedOff.Contains(backup.Id)).ToList();

    // The names of the verdict and the reports.
    private IReadOnlyList<BackupDestination> NameBackups() =>
        BackupNames.MakeDistinct(Destinations.Select(backup => backup.ToModel()).ToList());

    private string GetDistinctName(BackupDestinationViewModel backup) =>
        NameBackups().FirstOrDefault(named => named.Id == backup.Id)?.Name ?? backup.Name;

    private BackupQuestion AskAbout(
        IReadOnlyList<BackupDestinationViewModel> wanted,
        IReadOnlyList<string> turnedOff,
        Func<IReadOnlyList<string>, Task> start)
    {
        BackupDestinationViewModel? differentDrive = wanted.FirstOrDefault(backup => backup.IsDifferentDrive);
        List<BackupDestinationViewModel> backups = differentDrive is null
            ? wanted.Where(backup => backup.Availability != BackupAvailability.Connected).ToList()
            : [differentDrive];
        return WithText(new BackupQuestion(
            Message: string.Empty,
            Detail: string.Empty,
            CanTurnOff: wanted.Count > backups.Count,
            IsAboutADifferentDrive: differentDrive is not null,
            backups,
            turnedOff,
            IsAboutARefusedCopy: false,
            start));
    }

    private BackupQuestion AskToCheckInsteadOfCopying(BackupQuestion question) =>
        WithText(question with { IsAboutARefusedCopy = true, Start = StartVerificationAsync });

    private BackupQuestion WithText(BackupQuestion question)
    {
        string names = string.Join(", ", question.Backups.Select(GetDistinctName));
        bool isAboutOne = question.Backups.Count == 1;
        string message;
        string detail;
        if (question.IsAboutADifferentDrive)
        {
            message = $"{names} is on a different drive than before.";
            detail = $"Connect the right drive to continue, or use this one if {question.Backups[0].RootPath} is the right folder";
        }
        else
        {
            message = $"{names} {(isAboutOne ? "is" : "are")} not connected.";
            detail = $"Connect {(isAboutOne ? "it" : "them")} to continue";
        }

        detail += question.CanTurnOff
            ? $". You can also turn {(isAboutOne ? "it" : "them")} off for this run. The result will say so."
            : ".";
        return question.IsAboutARefusedCopy
            ? question with { Message = $"Nothing was copied. {message}", Detail = $"{detail} The card is then checked again." }
            : question with { Message = message, Detail = detail };
    }

    private Task StartAgainAsync(BackupQuestion question, IReadOnlyList<string> turnedOff)
    {
        BackupQuestion = null;
        return question.Start(turnedOff);
    }

    [RelayCommand]
    private Task RetryWithBackupsAsync() =>
        BackupQuestion is { } question ? StartAgainAsync(question, question.TurnedOff) : Task.CompletedTask;

    [RelayCommand]
    private Task TurnOffForThisRunAsync() => BackupQuestion is { CanTurnOff: true } question
        ? StartAgainAsync(question, [.. question.TurnedOff, .. question.Backups.Select(backup => backup.Id)])
        : Task.CompletedTask;

    [RelayCommand]
    private Task UseDifferentDriveAsync()
    {
        if (BackupQuestion is not { IsAboutADifferentDrive: true } question)
        {
            return Task.CompletedTask;
        }

        // First, because the backup reports a change that would take the question away.
        BackupQuestion = null;
        question.Backups[0].UseThisDrive();
        return question.Start(question.TurnedOff);
    }

    [RelayCommand]
    private void DismissBackupQuestion() => BackupQuestion = null;

    // A name is not an input of the check, so the results and the question stay and only show the new one.
    private void ShowNewNames()
    {
        if (BackupQuestion is { } question)
        {
            BackupQuestion = WithText(question);
        }

        IReadOnlyList<BackupDestination> named = NameBackups();
        RenameInDuplicates(named);
        RenameInResults(named);
    }

    private void RenameInDuplicates(IReadOnlyList<BackupDestination> named)
    {
        if (AllDuplicateGroups.Count == 0)
        {
            return;
        }

        List<DuplicateGroup> groups = AllDuplicateGroups
            .Select(group => group.Group with { Files = group.Group.Files.Select(Rename).ToList() })
            .ToList();
        AllDuplicateGroups.ReplaceAll(groups.Select(group => new DuplicateGroupViewModel(group)).ToList());
        ApplyDuplicateFilter();
        if (LastVerificationSummary?.DuplicateAnalysis is { } analysis)
        {
            LastVerificationSummary = LastVerificationSummary with { DuplicateAnalysis = analysis with { Groups = groups } };
        }

        DuplicateFileItem Rename(DuplicateFileItem file) =>
            file with { DestinationName = named.First(backup => backup.Id == file.DestinationId).Name };
    }

    private void RenameInResults(IReadOnlyList<BackupDestination> named)
    {
        if (LastVerificationSummary?.Backups is not { } coverage || CardMap is not { } map)
        {
            return;
        }

        BackupCoverage renamed = new(Rename(coverage.Checked), Rename(coverage.NotConnected), Rename(coverage.TurnedOff));
        LastVerificationSummary = LastVerificationSummary with { Backups = renamed };

        int selectedFile = SelectedMediaItem is null ? -1 : AllItems.IndexOf(SelectedMediaItem);
        bool wasInspectorOpen = IsInspectorOpen;
        ShowFiles(ParityMap.Build(map.Files, renamed.Checked, _cardMapCellCount), renamed.Checked);
        ApplyFileFilter();
        if (selectedFile >= 0)
        {
            SelectedMediaItem = AllItems[selectedFile];
            IsInspectorOpen = wasInspectorOpen;
        }

        IReadOnlyList<BackupDestination> Rename(IReadOnlyList<BackupDestination> backups) =>
            backups.Select(old => old with { Name = named.First(backup => backup.Id == old.Id).Name }).ToList();
    }
}
