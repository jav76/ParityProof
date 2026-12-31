using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Scripted snapshots and a scripted clock. The lifecycle of real operations is covered by the tests of MainViewModel.
/// </summary>
public sealed class RunViewModelTests
{
    private const string UNKNOWN_TIME = "Working out the time left, 413 MB/s overall.";

    private readonly ManualTimeProvider _clock = new();
    private readonly RunViewModel _run;
    private readonly List<string> _announcements = [];

    private TimeSpan _pausedTime;

    public RunViewModelTests()
    {
        _run = new RunViewModel(_clock);
        _run.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunViewModel.Announcement))
            {
                _announcements.Add(_run.Announcement);
            }
        };
    }

    private TimeSpan RunningTime => TimeSpan.FromTicks(_clock.GetTimestamp()) - _pausedTime;

    [Theory]
    [InlineData(OperationKind.Verification, OperationPhase.Starting, 0, "Looking for files", "Reading the folders of the card and the backups.", true)]
    [InlineData(OperationKind.Verification, OperationPhase.WaitingForBackups, 0, "Checking if the backups are connected", "A drive that was asleep can take a moment to answer.", true)]
    [InlineData(OperationKind.Verification, OperationPhase.LookingForFiles, 0, "Looking for files", "1,581 files found so far on the card and the backups.", true)]
    [InlineData(OperationKind.Verification, OperationPhase.ProcessingFiles, 1169, "Checking 412 of 1,169 files", UNKNOWN_TIME, false)]
    [InlineData(OperationKind.Verification, OperationPhase.LookingForDuplicates, 0, "Looking for duplicates", "Comparing the files on the backups.", true)]
    [InlineData(OperationKind.Verification, OperationPhase.LookingForDuplicates, 1169, "Comparing 412 of 1,169 files", "Looking for duplicates. " + UNKNOWN_TIME, false)]
    [InlineData(OperationKind.BackupCopy, OperationPhase.Starting, 0, "Getting ready to copy", "Nothing changes on the card.", true)]
    [InlineData(OperationKind.BackupCopy, OperationPhase.WaitingForBackups, 0, "Checking if the backups are connected", "A drive that was asleep can take a moment to answer.", true)]
    [InlineData(OperationKind.BackupCopy, OperationPhase.ProcessingFiles, 1169, "Copying 412 of 1,169 files", UNKNOWN_TIME, false)]
    [InlineData(OperationKind.DuplicateScan, OperationPhase.Starting, 0, "Looking for duplicates", "Reading the folders of the card and the backups.", true)]
    [InlineData(OperationKind.DuplicateScan, OperationPhase.LookingForFiles, 0, "Looking for duplicates", "1,581 files found so far on the card and the backups.", true)]
    [InlineData(OperationKind.DuplicateScan, OperationPhase.ProcessingFiles, 1169, "Comparing 412 of 1,169 files", "Looking for duplicates. " + UNKNOWN_TIME, false)]
    public void EveryPhase_HasItsOwnWords(
        OperationKind kind,
        OperationPhase phase,
        int totalFiles,
        string headline,
        string status,
        bool isIndeterminate)
    {
        DriveReading[] drives = phase == OperationPhase.LookingForFiles
            ? [Drive("card", 0) with { FilesFound = 1169 }, Drive("nas", 0) with { FilesFound = 412 }]
            : [];

        _run.Show(Snapshot(kind) with
        {
            Progress = Progress() with { Phase = phase, FilesTotal = totalFiles },
            Drives = drives
        });

        Assert.Equal(
            (headline, status, isIndeterminate),
            (_run.Display.Headline, _run.Display.Status, _run.Display.IsIndeterminate));
        Assert.True(_run.Display.CanPauseOrResume);
        Assert.Equal("Pause", _run.Display.PauseButtonText);
    }

    [Theory]
    [InlineData(OperationKind.Verification, OperationState.Pausing, "Checking 412 of 1,169 files", "Pausing once the current file is done.")]
    [InlineData(OperationKind.Verification, OperationState.Paused, "Check paused", "412 of 1,169 files checked. Press Resume to continue.")]
    [InlineData(OperationKind.Verification, OperationState.Cancelling, "Cancelling the check", "This can take a moment.")]
    [InlineData(OperationKind.BackupCopy, OperationState.Paused, "Copy paused", "412 of 1,169 files copied. Press Resume to continue.")]
    [InlineData(OperationKind.BackupCopy, OperationState.Cancelling, "Cancelling the copy", "A file that is only partly copied is removed.")]
    [InlineData(OperationKind.DuplicateScan, OperationState.Paused, "Duplicate scan paused", "412 of 1,169 files compared. Press Resume to continue.")]
    [InlineData(OperationKind.DuplicateScan, OperationState.Cancelling, "Cancelling the duplicate scan", "This can take a moment.")]
    public void PausingAndCancelling_AreShownAtOnce(OperationKind kind, OperationState state, string headline, string status)
    {
        _run.Show(Snapshot(kind));

        _run.Show(Snapshot(kind) with { State = state });

        RunDisplay display = _run.Display;
        Assert.Equal((headline, status), (display.Headline, display.Status));
        Assert.Equal(state == OperationState.Paused, display.IsPaused);
        Assert.Equal(state == OperationState.Paused, display.CanPauseOrResume);
        Assert.Equal(
            state switch { OperationState.Pausing => "Pausing...", OperationState.Paused => "Resume", _ => "Pause" },
            display.PauseButtonText);
        Assert.False(display.IsIndeterminate);
        Assert.InRange(display.Percentage, 33.3, 33.4);
    }

    [Theory]
    [InlineData(OperationState.Running, true)]
    [InlineData(OperationState.Pausing, true)]
    [InlineData(OperationState.Paused, false)]
    [InlineData(OperationState.Cancelling, false)]
    public void WhileTheTotalIsUnknown_TheBarMovesOnlyWhileWorkGoesOn(OperationState state, bool isMoving)
    {
        _run.Show(Snapshot(OperationKind.Verification) with
        {
            State = state,
            Progress = Progress() with { Phase = OperationPhase.LookingForFiles, FilesTotal = 0, BytesTotal = 0 }
        });

        Assert.Equal((isMoving, 0), (_run.Display.IsIndeterminate, _run.Display.Percentage));
    }

    [Fact]
    public void Progress_IsMeasuredInBytesAndInFilesWithoutThem()
    {
        _run.Show(Check(files: 1, total: 4) with { Progress = Progress() with { FilesDone = 1, FilesTotal = 4, BytesDone = 3, BytesTotal = 4 } });
        Assert.Equal(75, _run.Display.Percentage);

        _clock.Advance(TimeSpan.FromSeconds(1));
        _run.Show(Check(files: 1, total: 4) with { Progress = Progress() with { FilesDone = 1, FilesTotal = 4, BytesDone = 0, BytesTotal = 0 } });
        Assert.Equal(25, _run.Display.Percentage);
        Assert.Equal("Running for 1 min 5 s.", _run.Display.Totals);
    }

    [Fact]
    public void FrequentReports_AreShownFourTimesPerSecond()
    {
        int changes = 0;
        _run.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(RunViewModel.Display) ? 1 : 0;

        for (int file = 0; file < 2000; file++)
        {
            _run.Show(Check(file, total: 2000));
            _clock.Advance(TimeSpan.FromMilliseconds(1));
        }

        Assert.Equal(8, changes);
        Assert.Equal("Checking 1,750 of 2,000 files", _run.Display.Headline);
    }

    [Fact]
    public void Speeds_ChangeOncePerSecond()
    {
        List<string> speeds = [];
        for (int tick = 0; tick < 12; tick++)
        {
            _run.Show(Check(tick, total: 2000) with
            {
                Progress = Progress() with { FilesDone = tick, MegabytesPerSecond = 100 + tick },
                Drives = [Drive("nas", 50 + tick)]
            });
            speeds.Add($"{_run.Display.Status} {_run.Drives[0].SpeedText}");
            _clock.Advance(TimeSpan.FromMilliseconds(250));
        }

        Assert.Equal(
            [
                "Working out the time left, 100 MB/s overall. 50.0 MB/s",
                "Working out the time left, 104 MB/s overall. 54.0 MB/s",
                "Working out the time left, 108 MB/s overall. 58.0 MB/s"
            ],
            speeds.Distinct());
    }

    [Theory]
    [InlineData(0, "Working out the time left.")]
    [InlineData(4.23, "Working out the time left, 4.2 MB/s overall.")]
    [InlineData(1234.4, "Working out the time left, 1,234 MB/s overall.")]
    public void OverallSpeed_IsLeftOutWhileItIsUnknown(double speed, string expected)
    {
        _run.Show(Check(1, 10) with { Progress = Progress() with { MegabytesPerSecond = speed } });

        Assert.Equal(expected, _run.Display.Status);
    }

    [Theory]
    [InlineData(20, "Less than a minute left")]
    [InlineData(59, "Less than a minute left")]
    [InlineData(61, "About 1 minute left")]
    [InlineData(130, "About 2 minutes left")]
    [InlineData(560, "About 9 minutes left")]
    [InlineData(580, "About 10 minutes left")]
    [InlineData(1000, "About 15 minutes left")]
    [InlineData(3400, "About 55 minutes left")]
    [InlineData(3500, "About 1 hour left")]
    [InlineData(4300, "About 1 hour 10 minutes left")]
    [InlineData(7300, "About 2 hours left")]
    public void TimeLeft_IsSaidInRoundNumbers(int seconds, string expected)
    {
        ShowTimeLeft(seconds, forSeconds: 6);

        Assert.StartsWith(expected + ", ", _run.Display.Status);
    }

    [Fact]
    public void TimeLeft_IsShownOnceItHasBeenStableForFiveSeconds()
    {
        ShowTimeLeft(300, forSeconds: 4);
        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);

        ShowTimeLeft(120, forSeconds: 4);
        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);

        ShowTimeLeft(125, forSeconds: 2);
        Assert.Equal("About 2 minutes left, 413 MB/s overall.", _run.Display.Status);
    }

    // One early estimate and a long pause must not count as a stable estimate.
    [Fact]
    public void TimeLeft_DoesNotCountThePause()
    {
        ShowTimeLeft(120, forSeconds: 1);
        _run.Show(Check(412, 1169) with { State = OperationState.Paused, Elapsed = RunningTime });
        _clock.Advance(TimeSpan.FromMinutes(10));
        _pausedTime += TimeSpan.FromMinutes(10);

        ShowTimeLeft(120, forSeconds: 4);
        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);

        ShowTimeLeft(120, forSeconds: 1);
        Assert.Equal("About 2 minutes left, 413 MB/s overall.", _run.Display.Status);
    }

    [Fact]
    public void TimeLeft_DoesNotFollowAShortJump()
    {
        ShowTimeLeft(125, forSeconds: 6);

        ShowTimeLeft(600, forSeconds: 4);
        ShowTimeLeft(125, forSeconds: 1);
        ShowTimeLeft(170, forSeconds: 4);
        Assert.StartsWith("About 2 minutes left", _run.Display.Status);

        ShowTimeLeft(170, forSeconds: 2);
        Assert.StartsWith("About 3 minutes left", _run.Display.Status);
    }

    [Fact]
    public void TimeLeft_StartsAgainInTheNextPartOfTheRun()
    {
        ShowTimeLeft(125, forSeconds: 6);

        _run.Show(Check(0, 40) with
        {
            Progress = Progress() with { Phase = OperationPhase.LookingForDuplicates, TimeLeft = TimeSpan.FromSeconds(125) }
        });

        Assert.Equal("Looking for duplicates. " + UNKNOWN_TIME, _run.Display.Status);
    }

    [Fact]
    public void SlowestDrive_IsNamedAfterFiveSecondsAtHalfTheSpeedOfTheOthers()
    {
        ShowSpeeds(seconds: 4, Drive("card", 200), Drive("ssd", 84), Drive("nas", 42));
        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);

        ShowSpeeds(seconds: 2, Drive("card", 200), Drive("ssd", 84), Drive("nas", 42));
        Assert.Equal(UNKNOWN_TIME + " Backup nas is the slowest at 42 MB/s.", _run.Display.Status);
    }

    [Fact]
    public void SlowestDrive_CanBeTheCard()
    {
        ShowSpeeds(seconds: 6, Drive("card", 20), Drive("ssd", 84), Drive("nas", 42));

        Assert.EndsWith(" The card is the slowest at 20 MB/s.", _run.Display.Status);
    }

    [Fact]
    public void SlowestDrive_IsNotNamedWhenItIsNotClear()
    {
        ShowSpeeds(seconds: 10, Drive("card", 200), Drive("ssd", 83), Drive("nas", 42));
        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);
    }

    [Fact]
    public void SlowestDrive_IsNotNamedWhenOnlyOneIsMeasured()
    {
        ShowSpeeds(
            seconds: 10,
            Drive("card", 0),
            Drive("nas", 42),
            Drive("ssd", 200) with { WorkStatus = "WRITING" },
            Drive("usb", 300) with { ScanStatus = "SCANNING", WorkStatus = "PENDING" });

        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);
    }

    [Fact]
    public void SlowestDrive_IsNotNamedForAShortDip()
    {
        for (int round = 0; round < 4; round++)
        {
            ShowSpeeds(seconds: 4, Drive("ssd", 200), Drive("nas", 42));
            ShowSpeeds(seconds: 1, Drive("ssd", 200), Drive("nas", 190));
        }

        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);
    }

    [Fact]
    public void SlowestDrive_IsTakenBack()
    {
        ShowSpeeds(seconds: 6, Drive("ssd", 200), Drive("nas", 42));
        Assert.EndsWith("Backup nas is the slowest at 42 MB/s.", _run.Display.Status);

        // At once when another one is slower, and after a while when it catches up.
        ShowSpeeds(seconds: 1, Drive("ssd", 30), Drive("nas", 42));
        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);

        ShowSpeeds(seconds: 1, Drive("ssd", 200), Drive("nas", 42));
        Assert.EndsWith("Backup nas is the slowest at 42 MB/s.", _run.Display.Status);

        ShowSpeeds(seconds: 7, Drive("ssd", 200), Drive("nas", 190));
        Assert.Equal(UNKNOWN_TIME, _run.Display.Status);
    }

    [Fact]
    public void Strips_ShowTheResultsSoFar()
    {
        DriveReading[] drives = [Drive("card", 200), Drive("ssd", 200), Drive("nas", 200)];
        LiveResults results = CreateLiveResults();
        _run.Show(Snapshot(OperationKind.Verification));
        Assert.Null(_run.StripProgress);

        _run.Show(Snapshot(OperationKind.Verification) with
        {
            Progress = Progress() with
            {
                Phase = OperationPhase.LookingForFiles,
                FilesDone = 2,
                FilesTotal = 0,
                LiveResults = results
            },
            Drives = drives
        });
        Assert.Equal([new("Backup ssd"), new("Backup nas")], _run.StripProgress!);

        Finish(results, 0);
        _run.Show(Check(1, 4, results) with { Drives = drives });
        AssertLanes([MediaStatus.Verified, MediaStatus.Pending, MediaStatus.Pending, MediaStatus.Pending]);

        // The last report before the duplicates comes too soon to be shown, but the lanes must be full from then on.
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        Finish(results, 1, 2, 3);
        _run.Show(Check(4, 4, results) with { Drives = drives });
        AssertLanes([MediaStatus.Verified, MediaStatus.Pending, MediaStatus.Pending, MediaStatus.Pending]);

        // From here on, the numbers count other files.
        foreach (int compared in new[] { 0, 1, 40 })
        {
            _run.Show(Snapshot(OperationKind.Verification) with
            {
                Progress = Progress() with
                {
                    Phase = OperationPhase.LookingForDuplicates,
                    FilesDone = compared,
                    FilesTotal = 40,
                    LiveResults = results
                },
                Drives = []
            });
            AssertLanes([MediaStatus.Verified, MediaStatus.Verified, MediaStatus.Missing, MediaStatus.Missing]);
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        void AssertLanes(MediaStatus[] expected)
        {
            Assert.Equal(["Backup ssd", "Backup nas"], _run.StripProgress!.Select(lane => lane.BackupName));
            Assert.All(_run.StripProgress!, lane => Assert.Equal(expected, lane.Cells!.Select(cell => cell.Status)));
        }
    }

    [Fact]
    public void Strips_StayWithoutLiveResultsOnceTheyWereDiscarded()
    {
        LiveResults results = CreateLiveResults();
        _run.Show(Check(0, 4, results));
        Assert.Same(results, _run.LiveResults);

        _run.DiscardLiveResults();
        Finish(results, 2);
        _clock.Advance(TimeSpan.FromSeconds(1));
        _run.Show(Check(1, 4, results));
        _run.Show(Check(1, 4, results) with { State = OperationState.Pausing });

        Assert.Null(_run.StripProgress);
        Assert.Null(_run.LiveResults);
        Assert.Equal(["Check started.", "Pausing."], _announcements);
    }

    [Fact]
    public void Strips_OfTheLastCheckAreNotShownInTheNextOne()
    {
        _run.Show(Check(1169, 1169) with { Drives = [Drive("nas", 200)] });
        _run.Show(Check(1169, 1169) with { State = OperationState.Completed, Drives = [Drive("nas", 200)] });

        _run.Show(Snapshot(OperationKind.Verification) with { Progress = new OperationProgress() });

        Assert.Null(_run.StripProgress);
    }

    [Theory]
    [InlineData(OperationKind.BackupCopy)]
    [InlineData(OperationKind.DuplicateScan)]
    public void Strips_ShowNoResultsWhileFilesAreCopiedOrCompared(OperationKind kind)
    {
        _run.Show(Check(412, 1169) with { Drives = [Drive("nas", 200)] });
        Assert.NotNull(_run.StripProgress);

        _run.Show(Snapshot(kind) with { Drives = [Drive("nas", 200)] });

        Assert.Null(_run.StripProgress);
    }

    [Fact]
    public void Strips_DoNotChangeWithoutNewResults()
    {
        LiveResults results = CreateLiveResults();
        Finish(results, 0);
        _run.Show(Check(1, 4, results));
        IReadOnlyList<ParityStripProgress>? before = _run.StripProgress;

        _clock.Advance(TimeSpan.FromSeconds(1));
        _run.Show(Check(1, 4, results));
        Assert.Same(before, _run.StripProgress);

        Finish(results, 1);
        _clock.Advance(TimeSpan.FromSeconds(1));
        _run.Show(Check(2, 4, results));
        Assert.NotEqual(before, _run.StripProgress);
    }

    [Fact]
    public void Announcements_NameOnlyTheFirstProblemOfEveryCheck()
    {
        for (int check = 0; check < 2; check++)
        {
            LiveResults results = CreateLiveResults();
            _run.Show(Check(0, 4, results));
            for (int file = 0; file < 4; file++)
            {
                Finish(results, file);
                _clock.Advance(TimeSpan.FromSeconds(31));
                _run.Show(Check(file + 1, 4, results));
            }

            _run.Show(Check(4, 4) with { State = OperationState.Completed });
        }

        string[] expected =
        [
            "Check started.",
            "Checking 1 of 4 files.",
            "Checking 2 of 4 files.",
            "First problem found. The check is not finished.",
            "Checking 4 of 4 files.",
            "Check ended."
        ];
        Assert.Equal([.. expected, .. expected], _announcements);
    }

    [Fact]
    public void Announcements_AreAtMostOneForEveryQuarterAndEveryThirtySeconds()
    {
        // A run of 100 seconds, then one of 20 minutes, both with 20 reports per second.
        ShowWholeCheck(seconds: 100);
        Assert.Equal(
            [
                "Check started.",
                "Checking 300 of 1,000 files. About 1 minute left.",
                "Checking 600 of 1,000 files. Less than a minute left.",
                "Checking 900 of 1,000 files. Less than a minute left.",
                "Check ended."
            ],
            _announcements);

        _announcements.Clear();
        ShowWholeCheck(seconds: 1200);
        Assert.Equal(
            [
                "Check started.",
                "Checking 250 of 1,000 files. About 15 minutes left.",
                "Checking 500 of 1,000 files. About 10 minutes left.",
                "Checking 750 of 1,000 files. About 5 minutes left.",
                "Check ended."
            ],
            _announcements);
    }

    [Fact]
    public void Announcements_FollowPauseResumeCancelAndTheEnd()
    {
        OperationSnapshot copy = Snapshot(OperationKind.BackupCopy);
        foreach (OperationState state in new[]
            {
                OperationState.Running, OperationState.Pausing, OperationState.Paused, OperationState.Running,
                OperationState.Cancelling, OperationState.Cancelled
            })
        {
            _run.Show(copy with { State = state });
            _run.Show(copy with { State = state, Elapsed = copy.Elapsed + TimeSpan.FromSeconds(1) });
        }

        Assert.Equal(
            [
                "Copy started.",
                "Pausing.",
                "Copy paused. 412 of 1,169 files copied. Press Resume to continue.",
                "Copy resumed.",
                "Cancelling the copy.",
                "Copy cancelled."
            ],
            _announcements);
    }

    [Fact]
    public void Announcements_SayWhenACheckFollowsACopyAndWhenItFails()
    {
        _run.Show(Snapshot(OperationKind.BackupCopy));
        _run.Show(Snapshot(OperationKind.Verification));
        _run.Show(Snapshot(OperationKind.Verification) with { State = OperationState.Failed });

        Assert.Equal(["Copy started.", "Copy ended. Check started.", "Check failed."], _announcements);
    }

    [Fact]
    public void Announcements_DoNotCallARunWithoutAResultEnded()
    {
        _run.Show(Snapshot(OperationKind.Verification));
        _run.ExpectNoResult();
        _run.Show(Snapshot(OperationKind.Verification) with { State = OperationState.Completed });

        _run.Show(Snapshot(OperationKind.Verification));
        _run.Show(Snapshot(OperationKind.Verification) with { State = OperationState.Completed });

        Assert.Equal(["Check started.", "Check not done.", "Check started.", "Check ended."], _announcements);
    }

    // A listener that cancels makes the session publish a newer snapshot in the middle of the older one.
    [Fact]
    public void CancellingWhileTheStartIsShown_IsNotOverwritten()
    {
        bool hasCancelled = false;
        _run.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunViewModel.Display) && !hasCancelled)
            {
                hasCancelled = true;
                _run.Show(Snapshot(OperationKind.Verification) with { State = OperationState.Cancelling });
            }
        };

        _run.Show(Snapshot(OperationKind.Verification));

        Assert.Equal("Cancelling the check", _run.Display.Headline);
        Assert.Equal("Cancelling the check.", _run.Announcement);
    }

    [Fact]
    public void TheEnd_LeavesNothingButTheChoiceToShowDetails()
    {
        _run.AreDetailsShown = true;
        _run.Show(Check(412, 1169) with { Drives = [Drive("nas", 200)] });

        _run.Show(Check(1169, 1169) with { State = OperationState.Completed });
        Assert.Equal(new RunDisplay(), _run.Display);

        _run.Show(Snapshot(OperationKind.DuplicateScan) with { Progress = new OperationProgress() });
        Assert.True(_run.AreDetailsShown);
        Assert.Empty(_run.Drives);
        Assert.Null(_run.StripProgress);
    }

    private void ShowWholeCheck(int seconds)
    {
        int reports = seconds * 20;
        for (int report = 0; report < reports; report++)
        {
            _run.Show(Check((int)(1000L * report / reports), 1000) with
            {
                Progress = Progress() with
                {
                    FilesDone = (int)(1000L * report / reports),
                    FilesTotal = 1000,
                    TimeLeft = TimeSpan.FromSeconds(seconds - (report / 20.0))
                },
                Elapsed = RunningTime
            });
            _clock.Advance(TimeSpan.FromMilliseconds(50));
        }

        _run.Show(Check(1000, 1000) with { State = OperationState.Completed });
    }

    private void ShowTimeLeft(int seconds, int forSeconds)
    {
        for (int tick = 0; tick < forSeconds * 4; tick++)
        {
            _run.Show(Check(412, 1169) with
            {
                Progress = Progress() with { TimeLeft = TimeSpan.FromSeconds(seconds) },
                Elapsed = RunningTime
            });
            _clock.Advance(TimeSpan.FromMilliseconds(250));
        }
    }

    private void ShowSpeeds(int seconds, params DriveReading[] drives)
    {
        for (int tick = 0; tick < seconds; tick++)
        {
            _run.Show(Check(412, 1169) with { Drives = drives });
            _clock.Advance(TimeSpan.FromSeconds(1));
        }
    }

    private static DriveReading Drive(string id, double speed) =>
        new(id, $"Backup {id}", "COMPLETE", 1169, "VERIFYING", speed);

    private static OperationSnapshot Check(int files, int total, LiveResults? results = null) =>
        Snapshot(OperationKind.Verification) with
        {
            Progress = Progress() with { FilesDone = files, FilesTotal = total, LiveResults = results }
        };

    /// <summary>
    /// A check of four files. The last two are missing on both backups.
    /// </summary>
    private static LiveResults CreateLiveResults() =>
        new([new("ssd", "Backup ssd", "/ssd"), new("nas", "Backup nas", "/nas")], cellCount: 200);

    private static void Finish(LiveResults results, params int[] fileIndexes)
    {
        VerificationResultItem[] files = Enumerable.Range(0, 4)
            .Select(index => HeldVerificationEngine.CreateResult(
                "/card",
                $"DCIM/IMG_{index}.JPG",
                results.Backups,
                index < 2 ? MediaStatus.Verified : MediaStatus.Missing))
            .ToArray();
        results.Add(new VerificationProgress(string.Empty, 0, 4, 0, 0, string.Empty)
        {
            Files = files.Select(file => file.SourceFile).ToList(),
            FinishedFiles = fileIndexes.Select(index => new FinishedFile(index, files[index])).ToList()
        });
    }

    private static OperationSnapshot Snapshot(OperationKind kind) =>
        new(OperationState.Running, kind, Progress(), [], TimeSpan.FromSeconds(65), Error: null);

    private static OperationProgress Progress() => new(
        CurrentFile: "DCIM/IMG_0412.CR3",
        Phase: OperationPhase.ProcessingFiles,
        FilesDone: 412,
        FilesTotal: 1169,
        BytesDone: 19_000,
        BytesTotal: 57_000,
        MegabytesPerSecond: 412.6);
}
