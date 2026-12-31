using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;
using ParityProof.Engine.Matching;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Every state of the main window, described once. The window tests check all of them, and the pictures show them.
/// </summary>
internal static class WindowScenes
{
    public const string SCAN = "Scan for duplicates (Ctrl+D)";
    public const string SCAN_AGAIN = "Scan for duplicates again (Ctrl+D)";
    public const string CLEAR_FILTER = "Clear filter";
    public const string LIVE_LIST = "Problems found so far. The check is not finished. All files are listed at the end.";
    public const string OLD_LIST = "This list is from the last check, before the copy.";

    private const string CHECK = "Check backups (Ctrl+R)";
    private const string CHECK_AGAIN = "Check again (Ctrl+R)";
    private const string EXPORT = "Export report";
    private const string PAUSE = "Pause or Resume Current Operation (Ctrl+P)";
    private const string CANCEL = "Cancel Active Operation";
    private const string NOT_CHECKED = "Not checked yet";
    private const string FACTS = "Quick check of 1,169 files (51.17 GB) in 41 s.";
    private const string DUPLICATES_FOUND = "Duplicate scan complete: 2 duplicates found. 89.6 MB reclaimable.";

    private const int FILE_COUNT = 1169;
    private const int CHECKED_FILE_COUNT = 412;
    private const long TERABYTE = 1_099_511_627_776;

    public static IReadOnlyList<WindowScene> All { get; } =
    [
        new("first-run", "First run: no card and no backups yet", NOT_CHECKED, ShowFirstRunAsync)
        {
            PrimaryAction = CHECK,
            Strips = StripContent.None
        },
        new("ready", "Ready: a card and two backups, not checked yet", NOT_CHECKED, _ => Task.CompletedTask)
        {
            PrimaryAction = CHECK
        },
        new("scanning", "The start of a check, while it looks for files", "Looking for files", ShowScanAsync)
        {
            Actions = [PAUSE, CANCEL]
        },
        new("running", "A check without problems so far", "Checking 412 of 1,169 files", ShowCheckWithoutProblemsAsync)
        {
            Actions = [PAUSE, CANCEL],
            Strips = StripContent.Live
        },
        new("live-problems", "A check that has found problems", "Checking 412 of 1,169 files", app => ShowCheckAsync(app, OperationState.Running))
        {
            Actions = [PAUSE, CANCEL],
            ListsFiles = true,
            Strips = StripContent.Live,
            ListNote = LIVE_LIST
        },
        new("paused", "A paused check", "Check paused", app => ShowCheckAsync(app, OperationState.Paused))
        {
            Actions = [PAUSE, CANCEL],
            ListsFiles = true,
            Strips = StripContent.Live,
            ListNote = LIVE_LIST
        },
        new("cancel-question", "The question before a check is cancelled", "Checking 412 of 1,169 files", ShowCancelQuestionAsync)
        {
            PrimaryAction = "Yes, Cancel",
            Actions = ["Keep Running"],
            ListsFiles = true,
            Strips = StripContent.Live,
            ListNote = LIVE_LIST
        },
        new("cancelling", "A check that is being cancelled", "Cancelling the check", app => ShowCheckAsync(app, OperationState.Cancelling))
        {
            Actions = [CANCEL],
            DisabledActions = [PAUSE],
            ListsFiles = true,
            Strips = StripContent.Live,
            ListNote = LIVE_LIST
        },
        new("copying", "Missing files are copied to the backups", "Copying 12 of 177 files", ShowCopyAsync)
        {
            Actions = [PAUSE, CANCEL],
            ListsFiles = true,
            ListNote = OLD_LIST
        },
        new("copy-stopped", "A copy was stopped, so the list is from before it", "Check this card again before you format it", StopCopyAsync)
        {
            PrimaryAction = CHECK_AGAIN,
            Actions = ["Copy 180 files to the backups (Ctrl+Shift+C)"],
            ListsFiles = true,
            ListNote = OLD_LIST
        },
        new("safe", "Every file is on every backup", "This card is safe to format", CheckSafeCardAsync)
        {
            Actions = [CHECK_AGAIN, EXPORT],
            ListsFiles = true,
            IsSafe = true,
            Successes =
            [
                "This card is safe to format",
                "All 1,169 files have a good copy on every backup. Checked 2 backups: Studio SSD and Travel drive."
            ],
            Strips = StripContent.Final,
            Counts = ["All 1,169", "Verified 1,169", "Missing 0", "Partial 0", "Corrupt 0"],
            Facts = FACTS
        },
        new("not-fully-checked", "The file filter left out videos", "Not every file on this card was checked", CheckWithSkippedVideosAsync)
        {
            PrimaryAction = CHECK_AGAIN,
            Actions = [EXPORT],
            ListsFiles = true,
            Successes =
            [
                "All 1,169 checked files have a good copy on every backup. The file filter left out 12 files that were not " +
                "checked (.MP4). Checked 2 backups: Studio SSD and Travel drive. Choose a wider filter and check again " +
                "before you format the card."
            ],
            Strips = StripContent.Final,
            Counts = ["All 1,169", "Verified 1,169", "Missing 0", "Partial 0", "Corrupt 0"],
            Facts = FACTS
        },
        new("unknown-types", "The card has files of an unknown type", "Not every file on this card was checked", CheckWithUnknownTypesAsync)
        {
            PrimaryAction = CHECK_AGAIN,
            Actions = [EXPORT],
            ListsFiles = true,
            Successes =
            [
                "All 1,169 checked files have a good copy on every backup. The file filter left out 14 files that were not " +
                "checked (.mp4, .xyz, no extension). Checked 2 backups: Studio SSD and Travel drive. Choose a wider filter " +
                "and check again before you format the card. ParityProof cannot check 2 files of an unknown type (.xyz, no " +
                "extension). Look at them yourself and copy what you need before you format the card."
            ],
            Strips = StripContent.Final,
            Counts = ["All 1,169", "Verified 1,169", "Missing 0", "Partial 0", "Corrupt 0"],
            Facts = FACTS
        },
        new("partial", "One backup has every file, the other one does not", "Some backups are missing files", CheckPartialCardAsync)
        {
            PrimaryAction = "Copy 177 files to the backups (Ctrl+Shift+C)",
            Actions = [CHECK_AGAIN, EXPORT],
            ListsFiles = true,
            Successes =
            [
                "Every file is on at least one backup, but 177 files are not on all of them. Checked 2 backups: Studio SSD " +
                "and Travel drive."
            ],
            Strips = StripContent.Final,
            Counts = ["All 1,169", "Verified 992", "Missing 0", "Partial 177", "Corrupt 0"],
            Facts = FACTS
        },
        new("unsafe", "Files are missing, partly missing and damaged", "Do not format this card", CheckUnsafeCardAsync)
        {
            PrimaryAction = "Copy 180 files to the backups (Ctrl+Shift+C)",
            Actions = [CHECK_AGAIN, EXPORT],
            ListsFiles = true,
            Strips = StripContent.Final,
            Counts = ["All 1,169", "Verified 989", "Missing 20", "Partial 159", "Corrupt 1"],
            Facts = FACTS
        },
        new("no-media", "The card has no photos or videos", "No photos or videos found", CheckEmptyCardAsync)
        {
            PrimaryAction = CHECK_AGAIN,
            Counts = ["All 0", "Verified 0", "Missing 0", "Partial 0", "Corrupt 0"]
        },
        new("inputs-changed", "The check depth changed after a safe result", "Check this card again before you format it", ChangeInputsAsync)
        {
            PrimaryAction = CHECK_AGAIN
        },
        new("failed", "A check that ended with an error", NOT_CHECKED, FailAsync) { PrimaryAction = CHECK },
        new("backup-question", "A question about a backup on a different drive", NOT_CHECKED, AskAboutBackupAsync)
        {
            PrimaryAction = CHECK,
            Actions = ["Try again", "Use this drive", "Turn off for this run", "Cancel the question about the backups"]
        },
        new("duplicates-not-scanned", "Duplicates, before a scan", NOT_CHECKED, ShowDuplicatesTabAsync)
        {
            PrimaryAction = CHECK,
            Actions = [SCAN]
        },
        new("duplicates-scanning", "A duplicate scan after a safe result", "Looking for duplicates", ScanAfterSafeResultAsync)
        {
            Actions = [PAUSE, CANCEL],
            ListsFiles = true,
            Strips = StripContent.Hidden,
            Counts = ["All 1,169", "Verified 1,169", "Missing 0", "Partial 0", "Corrupt 0"]
        },
        new("duplicates-found", "Duplicates that a scan has found", NOT_CHECKED, FindDuplicatesAsync)
        {
            PrimaryAction = CHECK,
            Actions = [SCAN_AGAIN],
            Successes = [DUPLICATES_FOUND],
            Counts = ["Duplicates 2"]
        },
        new("duplicates-hidden", "Duplicates that a search hides", NOT_CHECKED, HideDuplicatesAsync)
        {
            PrimaryAction = CHECK,
            Actions = [SCAN_AGAIN, CLEAR_FILTER],
            Successes = [DUPLICATES_FOUND],
            Counts = ["Duplicates 2"]
        },
        new("duplicates-none", "A scan that has found no duplicates", NOT_CHECKED, FindNoDuplicatesAsync)
        {
            PrimaryAction = CHECK,
            Actions = [SCAN_AGAIN],
            Successes =
            [
                "Duplicate scan complete: No duplicates found on 2 backups.",
                "No duplicates found on 2 backups."
            ]
        },
        new("duplicates-no-media", "A duplicate scan of a card without photos", NOT_CHECKED, ScanEmptyCardAsync)
        {
            PrimaryAction = CHECK,
            Actions = [SCAN_AGAIN]
        }
    ];

    /// <summary>
    /// Brings a window that was opened without backups into the state.
    /// </summary>
    public static async Task ShowAsync(MainWindowHarness app, WindowScene scene)
    {
        app.ViewModel.Setup.AddDestination(app.CreateDirectory("Studio SSD"));
        app.ViewModel.Setup.AddDestination(app.CreateDirectory("Travel drive"));
        app.WaitForBackups();
        await scene.ShowAsync(app);
        app.WaitForBackups();
        app.WaitForCard();
        ShowSameSpaceEverywhere(app);
    }

    // The real space depends on the computer, and a warning about too little of it needs room in the layout.
    private static void ShowSameSpaceEverywhere(MainWindowHarness app)
    {
        foreach (BackupDestinationViewModel backup in app.ViewModel.Setup.Destinations
            .Where(backup => backup.Availability == BackupAvailability.Connected))
        {
            string? volumeId = backup.VolumeId is { Length: > 0 } id ? id : null;
            backup.Show(new BackupFolder(IsConnected: true, volumeId, 2 * TERABYTE, TERABYTE), blockedReason: string.Empty);
        }

        app.Settle();
    }

    private static Task ShowFirstRunAsync(MainWindowHarness app)
    {
        app.ViewModel.Setup.Destinations.Clear();
        app.ViewModel.Setup.SourcePath = string.Empty;
        return Task.CompletedTask;
    }

    private static Task ShowScanAsync(MainWindowHarness app)
    {
        app.ShowSnapshot(DesignTimeData.CreateScan());
        return Task.CompletedTask;
    }

    private static async Task ShowCheckWithoutProblemsAsync(MainWindowHarness app)
    {
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, FILE_COUNT).ToArray();
        await app.StartVerifyingAsync();
        app.Engine.ReportFinishedFiles(Enumerable.Range(0, CHECKED_FILE_COUNT).ToArray());
        while (app.ViewModel.StripProgress?.All(lane => lane.Cells is not null) != true)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    private static Task ShowCheckAsync(MainWindowHarness app, OperationState state)
    {
        app.ShowSnapshot(DesignTimeData.CreateCheck(state));
        return Task.CompletedTask;
    }

    private static async Task ShowCancelQuestionAsync(MainWindowHarness app)
    {
        await ShowCheckAsync(app, OperationState.Running);
        app.ViewModel.RequestCancelCommand.Execute(null);
    }

    private static async Task StopCopyAsync(MainWindowHarness app)
    {
        await CheckUnsafeCardAsync(app);
        Task copy = app.ViewModel.CopyMissingCommand.ExecuteAsync(null);
        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await copy;
    }

    private static async Task ShowCopyAsync(MainWindowHarness app)
    {
        await StopCopyAsync(app);
        app.ShowSnapshot(DesignTimeData.CreateCopy());
    }

    private static Task CheckSafeCardAsync(MainWindowHarness app) =>
        CheckAsync(app, OverallSafetyStatus.SafeToFormat, (_, _) => MediaStatus.Verified);

    private static Task CheckWithSkippedVideosAsync(MainWindowHarness app)
    {
        app.Engine.SkippedFileTypes = [new SkippedFileType(".MP4", 12)];
        return CheckAsync(app, OverallSafetyStatus.NotFullyChecked, (_, _) => MediaStatus.Verified);
    }

    private static Task CheckWithUnknownTypesAsync(MainWindowHarness app)
    {
        app.Engine.SkippedFileTypes = [new(".mp4", 12), new(".xyz", 1), new("", 1)];
        return CheckAsync(app, OverallSafetyStatus.NotFullyChecked, (_, _) => MediaStatus.Verified);
    }

    private static Task CheckPartialCardAsync(MainWindowHarness app) => CheckAsync(
        app,
        OverallSafetyStatus.PartiallyBackedUp,
        (file, backup) => backup == 1 && file is >= 640 and < 817 ? MediaStatus.Missing : MediaStatus.Verified);

    private static Task CheckUnsafeCardAsync(MainWindowHarness app) => CheckAsync(
        app,
        OverallSafetyStatus.UnsafeToFormat,
        (file, backup) => (file, backup) switch
        {
            ( >= 120 and < 140, _) => MediaStatus.Missing,
            ( >= 640 and < 799, 1) => MediaStatus.Missing,
            (300, 1) => MediaStatus.Corrupt,
            _ => MediaStatus.Verified
        });

    private static Task CheckAsync(
        MainWindowHarness app,
        OverallSafetyStatus status,
        Func<int, int, MediaStatus?> statusOnBackup)
    {
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, FILE_COUNT).ToArray();
        app.Engine.SafetyStatus = status;
        app.Engine.StatusOnBackup = statusOnBackup;
        return app.VerifyAsync();
    }

    private static Task CheckEmptyCardAsync(MainWindowHarness app)
    {
        app.Engine.SafetyStatus = OverallSafetyStatus.NoMediaFound;
        return app.VerifyAsync();
    }

    private static async Task ChangeInputsAsync(MainWindowHarness app)
    {
        await CheckSafeCardAsync(app);
        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
    }

    private static Task FailAsync(MainWindowHarness app)
    {
        app.Engine.Failure = new IOException("The device is not ready.");
        return app.VerifyAsync();
    }

    private static Task AskAboutBackupAsync(MainWindowHarness app)
    {
        BackupCardTests.ChangeDrive(app, app.ViewModel.Setup.Destinations[1]);
        return app.VerifyAsync();
    }

    private static Task ShowDuplicatesTabAsync(MainWindowHarness app)
    {
        app.ViewModel.ActiveTab = "Duplicates";
        return Task.CompletedTask;
    }

    private static async Task ScanAfterSafeResultAsync(MainWindowHarness app)
    {
        await CheckSafeCardAsync(app);
        await app.StartScanningDuplicatesAsync();
    }

    private static Task FindDuplicatesAsync(MainWindowHarness app)
    {
        app.WriteCardPhoto();
        app.DuplicateAnalyzer.Result = DuplicatesViewTests.CreateResult();
        return app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
    }

    private static async Task HideDuplicatesAsync(MainWindowHarness app)
    {
        await FindDuplicatesAsync(app);
        app.ViewModel.SearchText = "IMG_0815";
        app.ViewModel.ApplyFilterCommand.Execute(null);
    }

    private static Task FindNoDuplicatesAsync(MainWindowHarness app)
    {
        app.WriteCardPhoto();
        return app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
    }

    private static Task ScanEmptyCardAsync(MainWindowHarness app) =>
        app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
}
