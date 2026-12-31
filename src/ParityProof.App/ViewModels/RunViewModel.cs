using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using ParityProof.App.Operations;
using ParityProof.Core.Utils;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Turns the snapshots of the running operation into what the window and screen readers say about it. Checking, copying
/// and looking for duplicates all use it. Use it on the UI thread.
/// </summary>
public sealed partial class RunViewModel : ViewModelBase
{
    private const int ANNOUNCED_STEPS = 4;

    // The engine reports up to thousands of times per second. Changes of state are never held back.
    private static readonly TimeSpan _displayInterval = TimeSpan.FromMilliseconds(250);

    // Speeds change with every report, and nobody can read a number that changes more often than this.
    private static readonly TimeSpan _speedInterval = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan _announcementInterval = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _timeProvider;
    private readonly long _clockStart;

    private OperationSnapshot _latest = OperationSnapshot.Idle;
    private TimeLeftText _timeLeft = new();
    private SlowestDrive _slowestDrive = new();
    private DriveReading? _slowest;
    private double _megabytesPerSecond;
    private TimeSpan _displayedAt;
    private TimeSpan _speedsReadAt;
    private TimeSpan _announcedAt;
    private int _announcedSteps;
    private bool _hasNoResult;
    private bool _isProblemAnnounced;
    private bool _areLiveResultsDiscarded;

    public RunViewModel(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _clockStart = _timeProvider.GetTimestamp();
    }

    [ObservableProperty]
    private RunDisplay _display = new();

    /// <summary>
    /// One lane per backup with the results so far. Null until a check has said which backups it uses, in a check without
    /// backups, and after <see cref="DiscardLiveResults"/>. It changes together with <see cref="Display"/>, so both change
    /// rarely enough to be the signal for everything else that shows live results.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<ParityStripProgress>? _stripProgress;

    /// <summary>
    /// What a screen reader says next. It changes at the start and the end, when the user pauses, resumes or cancels, for
    /// the first problem, and for every quarter of the files, but then at most every 30 seconds.
    /// </summary>
    [ObservableProperty]
    private string _announcement = string.Empty;

    /// <summary>
    /// Stays as it is for the next operation, but is not saved.
    /// </summary>
    [ObservableProperty]
    private bool _areDetailsShown;

    public ObservableCollection<DriveActivityViewModel> Drives { get; } = [];

    /// <summary>
    /// What the running check has found so far. Null when no check runs, and after <see cref="DiscardLiveResults"/>.
    /// </summary>
    public LiveResults? LiveResults => _areLiveResultsDiscarded ? null : _latest.Progress.LiveResults;

    /// <summary>
    /// The running operation will end without a result, for example because a backup is not connected. The end is then
    /// not announced like that of a complete run.
    /// </summary>
    public void ExpectNoResult() => _hasNoResult = true;

    /// <summary>
    /// Shows nothing more of what the running check finds. The next operation starts anew.
    /// </summary>
    public void DiscardLiveResults()
    {
        _areLiveResultsDiscarded = true;
        StripProgress = null;
    }

    public void Show(OperationSnapshot snapshot)
    {
        OperationSnapshot previous = _latest;
        _latest = snapshot;
        if (!snapshot.IsActive)
        {
            Display = new RunDisplay();
            if (previous.IsActive)
            {
                Announcement = $"{GetName(previous.Kind)} {DescribeEnd(snapshot.State)}.";
            }

            return;
        }

        bool isNewStep = !previous.IsActive || snapshot.Kind != previous.Kind;
        bool isNewPhase = isNewStep || snapshot.Progress.Phase != previous.Progress.Phase;
        bool isNewState = isNewStep || snapshot.State != previous.State;
        TimeSpan now = _timeProvider.GetElapsedTime(_clockStart);
        if (isNewStep)
        {
            StripProgress = null;
            Drives.Clear();
            _hasNoResult = false;
            _isProblemAnnounced = false;
            _areLiveResultsDiscarded = false;
        }

        if (isNewPhase)
        {
            _timeLeft = new TimeLeftText();
            _slowestDrive = new SlowestDrive();
            _announcedSteps = 0;
        }
        else if (!isNewState && now - _displayedAt < _displayInterval)
        {
            return;
        }

        _displayedAt = now;
        if (isNewPhase || isNewState || now - _speedsReadAt >= _speedInterval)
        {
            _speedsReadAt = now;
            ReadSpeeds(snapshot, now);
        }

        if (snapshot.State == OperationState.Running)
        {
            _timeLeft.Update(snapshot.Progress.TimeLeft, snapshot.Elapsed);
        }

        ShowInStrip(snapshot);
        Display = Describe(snapshot);

        // A handler can pause or cancel, and then a newer snapshot was announced before this one.
        if (ReferenceEquals(_latest, snapshot))
        {
            AnnounceChange(previous, snapshot, isNewStep, isNewState, now);
        }
    }

    private static string GetName(OperationKind? kind) => kind switch
    {
        OperationKind.BackupCopy => "Copy",
        OperationKind.DuplicateScan => "Duplicate scan",
        _ => "Check"
    };

    private string DescribeEnd(OperationState state) => state switch
    {
        OperationState.Completed when _hasNoResult => "not done",
        OperationState.Completed => "ended",
        OperationState.Cancelled => "cancelled",
        _ => "failed"
    };

    private void ReadSpeeds(OperationSnapshot snapshot, TimeSpan now)
    {
        _megabytesPerSecond = snapshot.Progress.MegabytesPerSecond;
        _slowest = _slowestDrive.Update(snapshot.Drives, now);
        foreach (DriveActivityViewModel gone in Drives.Where(row => snapshot.Drives.All(drive => drive.Id != row.Id)).ToList())
        {
            Drives.Remove(gone);
        }

        foreach (DriveReading drive in snapshot.Drives)
        {
            DriveActivityViewModel? row = Drives.FirstOrDefault(row => row.Id == drive.Id);
            if (row is null)
            {
                row = new DriveActivityViewModel(drive.Id, drive.Name);
                Drives.Add(row);
            }

            row.Update(drive);
        }
    }

    private void ShowInStrip(OperationSnapshot snapshot)
    {
        if (snapshot.Kind != OperationKind.Verification || _areLiveResultsDiscarded)
        {
            return;
        }

        List<ParityStripProgress> lanes = snapshot.Progress.LiveResults?.GetRows() is { Count: > 0 } rows
            ? rows.Select(row => new ParityStripProgress(row.Destination.Name) { Cells = row.Cells }).ToList()
            : snapshot.Drives.Where(drive => !drive.IsCard).Select(backup => new ParityStripProgress(backup.Name)).ToList();
        if (lanes.Count > 0 && StripProgress?.SequenceEqual(lanes) != true)
        {
            StripProgress = lanes;
        }
    }

    private RunDisplay Describe(OperationSnapshot snapshot)
    {
        OperationProgress progress = snapshot.Progress;
        double percentage = (progress.FilesTotal, progress.BytesTotal) switch
        {
            (0, _) => 0,
            (_, > 0) => progress.BytesDone * 100.0 / progress.BytesTotal,
            _ => progress.FilesDone * 100.0 / progress.FilesTotal
        };
        return new RunDisplay(
            Headline: DescribeHeadline(snapshot),
            Status: DescribeStatus(snapshot),
            Percentage: Math.Min(100, percentage),
            IsIndeterminate: progress.FilesTotal == 0 && snapshot.State is OperationState.Running or OperationState.Pausing,
            IsPaused: snapshot.State == OperationState.Paused,
            CanPauseOrResume: snapshot.State is OperationState.Running or OperationState.Paused,
            PauseButtonText: snapshot.State switch
            {
                OperationState.Pausing => "Pausing...",
                OperationState.Paused => "Resume",
                _ => "Pause"
            },
            CurrentItemLabel: progress.FilesTotal == 0 ? "Current folder" : "Current file",
            CurrentItem: DescribeCurrentItem(progress),
            Totals: DescribeTotals(snapshot));
    }

    private static string DescribeHeadline(OperationSnapshot snapshot)
    {
        OperationProgress progress = snapshot.Progress;
        switch (snapshot.State)
        {
            case OperationState.Paused:
                return $"{GetName(snapshot.Kind)} paused";
            case OperationState.Cancelling:
                return $"Cancelling the {GetName(snapshot.Kind).ToLowerInvariant()}";
        }

        bool isAboutDuplicates = IsAboutDuplicates(snapshot);
        if (progress.Phase == OperationPhase.WaitingForBackups)
        {
            return "Checking if the backups are connected";
        }

        if (progress.FilesTotal == 0)
        {
            return (snapshot.Kind, isAboutDuplicates) switch
            {
                (OperationKind.BackupCopy, _) => "Getting ready to copy",
                (_, true) => "Looking for duplicates",
                _ => "Looking for files"
            };
        }

        string verb = (snapshot.Kind, isAboutDuplicates) switch
        {
            (OperationKind.BackupCopy, _) => "Copying",
            (_, true) => "Comparing",
            _ => "Checking"
        };
        return $"{verb} {CountFiles(progress)}";
    }

    private string DescribeStatus(OperationSnapshot snapshot)
    {
        OperationProgress progress = snapshot.Progress;
        bool isAboutDuplicates = IsAboutDuplicates(snapshot);
        switch (snapshot.State)
        {
            case OperationState.Pausing:
                return "Pausing once the current file is done.";
            case OperationState.Paused when progress.FilesTotal > 0:
                string done = (snapshot.Kind, isAboutDuplicates) switch
                {
                    (OperationKind.BackupCopy, _) => "copied",
                    (_, true) => "compared",
                    _ => "checked"
                };
                return $"{CountFiles(progress)} {done}. Press Resume to continue.";
            case OperationState.Paused:
                return "Press Resume to continue.";
            case OperationState.Cancelling:
                return snapshot.Kind == OperationKind.BackupCopy
                    ? "A file that is only partly copied is removed."
                    : "This can take a moment.";
        }

        switch (progress.Phase)
        {
            case OperationPhase.WaitingForBackups:
                return "A drive that was asleep can take a moment to answer.";
            case OperationPhase.Starting when snapshot.Kind == OperationKind.BackupCopy:
                return "Nothing changes on the card.";
            case OperationPhase.Starting or OperationPhase.LookingForFiles:
                int found = snapshot.Drives.Sum(drive => drive.FilesFound);
                return found == 0
                    ? "Reading the folders of the card and the backups."
                    : $"{found:N0} {(found == 1 ? "file" : "files")} found so far on the card and the backups.";
        }

        List<string> sentences = [];
        if (isAboutDuplicates)
        {
            sentences.Add(progress.FilesTotal == 0 ? "Comparing the files on the backups." : "Looking for duplicates.");
        }

        if (progress.FilesTotal > 0)
        {
            string speed = _megabytesPerSecond > 0 ? $", {FormatSpeed(_megabytesPerSecond)} overall" : string.Empty;
            sentences.Add($"{_timeLeft.Text ?? "Working out the time left"}{speed}.");
        }

        if (_slowest is not null)
        {
            string name = _slowest.IsCard ? "The card" : _slowest.Name;
            sentences.Add($"{name} is the slowest at {FormatSpeed(_slowest.MegabytesPerSecond)}.");
        }

        return string.Join(' ', sentences);
    }

    // Only a copy reports how far it is within a file.
    private static string DescribeCurrentItem(OperationProgress progress) =>
        progress.CurrentFileBytesTotal > progress.CurrentFileBytesDone && progress.CurrentFile.Length > 0
            ? $"{progress.CurrentFile} ({ByteSizeFormatter.Format(progress.CurrentFileBytesDone)} of " +
                $"{ByteSizeFormatter.Format(progress.CurrentFileBytesTotal)})"
            : progress.CurrentFile;

    private static string DescribeTotals(OperationSnapshot snapshot)
    {
        OperationProgress progress = snapshot.Progress;
        string elapsed = $"Running for {MainViewModel.FormatDuration(snapshot.Elapsed)}.";
        return progress.BytesTotal == 0
            ? elapsed
            : $"{ByteSizeFormatter.Format(progress.BytesDone)} of {ByteSizeFormatter.Format(progress.BytesTotal)}. {elapsed}";
    }

    private static bool IsAboutDuplicates(OperationSnapshot snapshot) =>
        snapshot.Kind == OperationKind.DuplicateScan || snapshot.Progress.Phase == OperationPhase.LookingForDuplicates;

    private static string CountFiles(OperationProgress progress) =>
        $"{progress.FilesDone:N0} of {progress.FilesTotal:N0} {(progress.FilesTotal == 1 ? "file" : "files")}";

    private static string FormatSpeed(double megabytesPerSecond) =>
        megabytesPerSecond < 10 ? $"{megabytesPerSecond:F1} MB/s" : $"{megabytesPerSecond:N0} MB/s";

    private void AnnounceChange(
        OperationSnapshot previous,
        OperationSnapshot snapshot,
        bool isNewStep,
        bool isNewState,
        TimeSpan now)
    {
        string name = GetName(snapshot.Kind);
        OperationProgress progress = snapshot.Progress;
        if (isNewStep)
        {
            Announce(previous.IsActive ? $"{GetName(previous.Kind)} ended. {name} started." : $"{name} started.");
        }
        else if (isNewState)
        {
            Announce(snapshot.State switch
            {
                OperationState.Pausing => "Pausing.",
                OperationState.Paused => $"{Display.Headline}. {Display.Status}",
                OperationState.Cancelling => $"{Display.Headline}.",
                _ => $"{name} resumed."
            });
        }
        else if (snapshot.State == OperationState.Running && !_isProblemAnnounced && LiveResults?.HasProblems == true)
        {
            _isProblemAnnounced = true;
            Announce("First problem found. The check is not finished.");
        }
        else if (snapshot.State == OperationState.Running && progress.FilesTotal > 0)
        {
            int steps = (int)((long)progress.FilesDone * ANNOUNCED_STEPS / progress.FilesTotal);
            if (steps > _announcedSteps && now - _announcedAt >= _announcementInterval)
            {
                _announcedSteps = steps;
                Announce(_timeLeft.Text is null ? $"{Display.Headline}." : $"{Display.Headline}. {_timeLeft.Text}.");
            }
        }

        void Announce(string text)
        {
            _announcedAt = now;
            Announcement = text;
        }
    }
}
