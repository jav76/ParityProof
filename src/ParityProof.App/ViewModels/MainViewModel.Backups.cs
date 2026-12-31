using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParityProof.App.Operations;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Makes sure that a backup that cannot be used is never passed over in silence.
/// </summary>
public sealed partial class MainViewModel
{
    // The backups that the shown results or the active operation are about.
    private readonly HashSet<string> _usedBackupIds = [];

    // The active operation has not run, because a backup cannot be used.
    private bool _isOperationRefused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupQuestion))]
    private BackupQuestion? _backupQuestion;

    public bool HasBackupQuestion => BackupQuestion is not null;

    private void OnAvailabilityChanged(object? sender, EventArgs e)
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
        List<BackupDestinationViewModel> all = Setup.Destinations.ToList();
        List<BackupDestinationViewModel> wanted = GetWantedBackups(turnedOff);

        // The start of the operation takes away the last message and question. A drive that answers at once must not
        // bring up a new one before that.
        await Task.Yield();
        await Setup.LookAtAsync(wanted).ConfigureAwait(true);

        if (run.IsCancelRequested)
        {
            return null;
        }

        if (wanted.FirstOrDefault(backup => backup.BlockedReason.Length > 0) is { } blocked)
        {
            _isOperationRefused = true;
            blocked.Problem = blocked.BlockedReason;
            return null;
        }

        if (wanted.Any(backup => backup.Availability != BackupAvailability.Connected))
        {
            _isOperationRefused = true;
            BackupQuestion = AskAbout(wanted, turnedOff, start);
            return null;
        }

        IReadOnlyList<BackupDestination> named = SetupViewModel.NameBackups(all);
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
        Task delay = Task.Delay(SetupViewModel.SlowDriveDelay, step.CancellationToken);
        if (await Task.WhenAny(preparation, delay).ConfigureAwait(false) != preparation)
        {
            step.Report<string>(phase => new OperationProgress(Phase: phase)).Report("Checking if the backups are connected...");
        }

        return await preparation.WaitAsync(step.CancellationToken).ConfigureAwait(false);
    }

    private List<BackupDestinationViewModel> GetWantedBackups(IReadOnlyList<string> turnedOff) =>
        Setup.Destinations.Where(backup => backup.IsEnabled && !turnedOff.Contains(backup.Id)).ToList();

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
        string names = string.Join(", ", question.Backups.Select(Setup.GetDistinctName));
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
    private void OnNamesChanged(object? sender, EventArgs e)
    {
        if (BackupQuestion is { } question)
        {
            BackupQuestion = WithText(question);
        }

        IReadOnlyList<BackupDestination> named = Setup.Inputs.Backups;
        RenameInDuplicates(named);
        RenameInResults(named);
        NotifyBackupsShownChanged();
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
