using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using ParityProof.App.Controls;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;
using ParityProof.Engine.Matching;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The pictures of the window in the README. They are only saved when the environment asks for it.
/// </summary>
public sealed class ReadmePictureTests : MainWindowTest
{
    public const string FOLDER = "resources/screenshots";

    private const string SAVE_VARIABLE = "PARITYPROOF_README_PICTURES";
    private const string CARD = "/media/EOS_DIGITAL";
    private const int FILE_COUNT = 1169;
    private const long FILE_LENGTH = 47_185_920;
    private const long TERABYTE = 1_099_511_627_776;

    // The same as in the sample check of DesignTimeData, so that the running check fits the other pictures.
    private static readonly string[] _backups = ["/media/Studio SSD", "/media/Travel drive"];

    [AvaloniaTheory]
    [InlineData("unsafe", ThemeChoice.Dark, "Do not format this card")]
    [InlineData("safe", ThemeChoice.Light, "This card is safe to format")]
    [InlineData("running", ThemeChoice.Dark, "Checking 412 of 1,169 files")]
    public async Task Picture_ShowsOnlySampleData(string name, ThemeChoice theme, string headline)
    {
        // The same numbers on every computer. The change ends with this method, because it is async.
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        // Close to the width of a picture on GitHub, so that the text stays readable, with twice the pixels.
        MainWindowHarness app = Open(1120, 720, backupCount: 0);
        app.Window.SetRenderScaling(2);
        app.ViewModel.Theme = theme;
        SetUpSampleFolders(app);
        switch (name)
        {
            case "unsafe":
                await ShowResultAsync(app, OverallSafetyStatus.UnsafeToFormat, GetStatusOnUnsafeCard);
                break;
            case "safe":
                await ShowResultAsync(app, OverallSafetyStatus.SafeToFormat, (_, _) => MediaStatus.Verified);
                break;
            default:
                await ShowRunningCheckAsync(app);
                break;
        }

        ShowBackupsAsConnected(app);

        string[] texts = WindowPictures.FindTexts(app).ToArray();
        Assert.Contains(headline, texts);
        Assert.Contains(CARD, texts);
        Assert.All(_backups, backup => Assert.Contains(backup, texts));
        Assert.Equal(2, texts.Count(text => text == "1.0 TB free of 2.0 TB"));
        Assert.DoesNotContain(texts, text => text.Contains(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(SAVE_VARIABLE)))
        {
            app.SaveScreenshot(Path.Combine(SourceText.FindRepositoryRoot(), FOLDER, name + ".png"));
        }
    }

    private static void SetUpSampleFolders(MainWindowHarness app)
    {
        app.ViewModel.Setup.DoesCardFolderExist = _ => true;
        app.ViewModel.Setup.SourcePath = CARD;
        foreach (string backup in _backups)
        {
            app.ViewModel.Setup.AddDestination(backup);
        }

        app.WaitForCard();
        app.WaitForBackups();
    }

    // The folders do not exist, and the app looks at them again after a check. So this comes last.
    private static void ShowBackupsAsConnected(MainWindowHarness app)
    {
        app.WaitForBackups();
        foreach (BackupDestinationViewModel backup in app.ViewModel.Setup.Destinations)
        {
            BackupFolder folder = new(IsConnected: true, VolumeId: backup.Name, 2 * TERABYTE, TERABYTE);
            backup.Show(folder, blockedReason: string.Empty);
        }

        app.Settle();
    }

    private static async Task ShowResultAsync(
        MainWindowHarness app,
        OverallSafetyStatus status,
        Func<int, int, MediaStatus?> statusOnBackup)
    {
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, FILE_COUNT).ToArray();
        app.Engine.SafetyStatus = status;
        app.Engine.StatusOnBackup = statusOnBackup;
        app.Engine.PathAndLength = file => ($"DCIM/100EOSR5/IMG_{file + 1:0000}.CR3", FILE_LENGTH);
        IReadOnlyList<BackupDestination> backups = app.ViewModel.Setup.Inputs.Backups;
        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
            await app.Engine.VerifyAsync(CARD, backups, VerificationMode.Quick, FilterPreset.PhotosOnly);
        BackupCoverage coverage = new(backups, [], []);
        app.ViewModel.ApplyVerificationResults(
            summary.WithBackups(coverage) with { TotalBytes = FILE_COUNT * FILE_LENGTH },
            results,
            ParityMap.Build(results, backups, MainViewModel.CARD_MAP_CELL_COUNT),
            scannedDuplicates: false,
            connectedBackupCount: 0,
            coverage);

        // Before the wait: rows that appear during it would have the number format of the system.
        app.Settle();
        await CardStripTests.WaitForCellsAsync(app);
    }

    // The time left only appears with a second report. The first one has no drives, so that the slowest drive is not named,
    // however slow this computer is.
    private static async Task ShowRunningCheckAsync(MainWindowHarness app)
    {
        OperationSnapshot check = DesignTimeData.CreateCheck(OperationState.Running);
        ParityStrip strip = app.Find<ParityStrip>("Card by backup");
        check.Progress.LiveResults!.SetCellCount(strip.CellCapacity);
        app.ShowSnapshot(check with { Drives = [], Elapsed = check.Elapsed - TimeSpan.FromSeconds(5) });
        await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
        app.ShowSnapshot(check);

        Assert.Contains("About 2 minutes left, 413 MB/s overall.", WindowPictures.FindTexts(app));
        Assert.All(strip.Progress!, lane => Assert.Equal(strip.CellCapacity, lane.Cells!.Count));
    }

    // The end of the running check: what that one has found so far is here too.
    private static MediaStatus? GetStatusOnUnsafeCard(int file, int backup) => (file, backup) switch
    {
        ( >= 120 and < 140, 1) => MediaStatus.Missing,
        (300, 1) => MediaStatus.Corrupt,
        ( >= 640 and < 660, _) => MediaStatus.Missing,
        ( >= 660 and < 799, 1) => MediaStatus.Missing,
        _ => MediaStatus.Verified
    };
}
