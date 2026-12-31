using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The parity strip in the window, with the real view model behind it.
/// </summary>
public sealed class CardStripTests : MainWindowTest
{
    private const string OLD_LIST = "This list is from the last check, before the copy.";

    [AvaloniaFact]
    public async Task BeforeACheck_OneLanePerBackupInUseSaysNotChecked()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 3);
        app.ViewModel.Setup.Destinations[1].IsEnabled = false;
        app.ViewModel.Setup.Destinations[2].Name = "Studio NAS";
        app.Settle();
        AssertUnchecked(app, "Backup 1", "Studio NAS");

        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        Assert.Null(FindStrip(app).Progress);
        Assert.Equal(["Backup 1", "Studio NAS"], FindStrip(app).Map!.Rows.Select(row => row.Destination.Name));

        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
        app.Settle();
        Assert.Null(FindStrip(app).Map);
        AssertUnchecked(app, "Backup 1", "Studio NAS");
    }

    [AvaloniaFact]
    public void WithoutABackup_ThereIsNoStrip()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 0);
        Assert.DoesNotContain(app.Window.GetVisualDescendants(), visual => visual is ParityStrip);

        app.ViewModel.Setup.AddDestination(app.CreateDirectory("Archive"));
        app.Settle();
        AssertUnchecked(app, "Archive");

        app.ViewModel.Setup.RemoveDestinationCommand.Execute(app.ViewModel.Setup.Destinations[0]);
        app.Settle();
        Assert.False(FindStrip(app).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void OnlyTheNameAndTheSwitchOfABackup_ChangeTheLanes()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        BackupDestinationViewModel backup = app.ViewModel.Setup.Destinations[0];
        int changes = 0;
        app.ViewModel.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(MainViewModel.StripProgress) ? 1 : 0;

        backup.Show(BackupFolder.NotConnected, blockedReason: string.Empty);
        Assert.Equal(0, changes);

        backup.Name = "Studio NAS";
        Assert.Equal(1, changes);
        backup.IsEnabled = false;
        Assert.Equal(2, changes);
    }

    [AvaloniaFact]
    public async Task ACardWithoutMedia_IsShownAsNotChecked()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.SafetyStatus = OverallSafetyStatus.NoMediaFound;

        await app.VerifyAsync();

        AssertUnchecked(app, "Backup 1");
    }

    [AvaloniaFact]
    public async Task WhileDuplicatesAreLookedFor_TheResultIsHiddenAndComesBack()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        Assert.Null(FindStrip(app).Progress);
        double height = FindStrip(app).Bounds.Height;

        await app.StartScanningDuplicatesAsync();

        Assert.Equal(
            [
                new ParityStripProgress("Backup 1") { IsResultHidden = true },
                new ParityStripProgress("Backup 2") { IsResultHidden = true }
            ],
            FindStrip(app).Progress!);
        Assert.Equal(["Not shown during the duplicate scan"], ShownLegend(app));

        // The scan changes no backup, so the list and its counts are still true.
        Assert.Equal(["2", "1", "1", "0", "0"], ShownCounts(app));
        Assert.Equal(2, app.ViewModel.FilteredItems.Count);
        Assert.False(app.ViewModel.IsFileListLive);
        Assert.False(IsTextShown(app, OLD_LIST));
        Assert.Equal(height, FindStrip(app).Bounds.Height);

        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await app.WaitUntilOperationEndsAsync();
        Assert.Null(FindStrip(app).Progress);
        Assert.Equal(["Verified", "Missing", "Corrupt"], ShownLegend(app));
    }

    [AvaloniaFact]
    public async Task WhileACheckRuns_TheLanesFillAndTheOldResultCannotBeSelected()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 100).ToArray();
        await app.VerifyAsync();
        app.ViewModel.SelectedRange = new ParityMapRange(10, 20);

        await app.StartVerifyingAsync();

        AssertUnchecked(app, "Backup 1", "Backup 2");
        await ReportFinishedFilesAsync(app, Enumerable.Range(0, 50).ToArray());
        ParityStrip strip = FindStrip(app);
        Assert.Equal(["Backup 1", "Backup 2"], strip.Progress!.Select(lane => lane.BackupName));
        Assert.All(strip.Progress!, lane => Assert.Equal(50, lane.Cells!.Sum(cell => cell.VerifiedCount)));
        Assert.All(strip.Progress!, lane => Assert.Equal(50, lane.Cells!.Sum(cell => cell.NotCheckedCount)));
        Assert.Equal(["Check not finished, results so far:", "Verified", "Missing", "Corrupt", "Not checked"], ShownLegend(app));
        app.AssertFullyVisible(strip);
        Drag(app, 0.1, 0.3);
        Assert.Null(app.ViewModel.SelectedRange);
    }

    [AvaloniaFact]
    public async Task WhileFilesAreCopied_NothingLooksChecked()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();

        app.ShowSnapshot(DesignTimeData.CreateScan() with { Kind = OperationKind.DuplicateScan });
        app.ShowSnapshot(DesignTimeData.CreateCopy());

        AssertUnchecked(app, "Backup 1", "Backup 2");
        Assert.Equal(["Not checked"], ShownLegend(app));
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public async Task ACopyThatWasStopped_LeavesNoOldResultInTheStripOrTheTabs(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        app.WriteCardPhoto();
        app.DuplicateAnalyzer.Result = DuplicatesViewTests.CreateResult();
        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.ViewModel.ActiveTab = "All";
        app.Settle();
        Assert.Null(FindStrip(app).Progress);
        Assert.Equal(["3", "2", "1", "0", "0", "2"], ShownCounts(app));
        Assert.False(IsTextShown(app, OLD_LIST));
        app.ViewModel.SelectedRange = new ParityMapRange(1, 2);

        Task copy = app.ViewModel.CopyMissingCommand.ExecuteAsync(null);
        Assert.True(app.ViewModel.IsOperationActive);
        Assert.Empty(ShownCounts(app));
        Assert.True(IsTextShown(app, OLD_LIST));
        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await copy;
        app.Settle();

        Assert.Equal(SafetyVerdictKind.InputsChanged, app.ViewModel.Verdict.Kind);
        AssertUnchecked(app, "Backup 1", "Backup 2");
        Assert.Empty(ShownCounts(app));
        app.AssertFullyVisible(FindText(app, OLD_LIST));
        Assert.False(IsTextShown(app, "Tab counts are for the whole card."));
        Assert.Equal(2, app.ViewModel.FilteredItems.Count);
        app.AssertFullyVisible(app.Find<Button>("Copy 1 file"));

        app.ViewModel.ActiveTab = "Duplicates";
        app.Settle();
        Assert.False(IsTextShown(app, OLD_LIST));
        Assert.False(IsTextShown(app, "Reclaimable"));
        app.AssertFullyVisible(app.Find<Button>("Scan for duplicates (Ctrl+D)"));

        await app.VerifyAsync();
        Assert.Null(FindStrip(app).Progress);
        Assert.Equal(["3", "2", "1", "0", "0"], ShownCounts(app));
        Assert.False(IsTextShown(app, OLD_LIST));
    }

    // Nothing was copied, so the result is still true.
    [AvaloniaFact]
    public async Task ACopyThatCouldNotStart_KeepsTheStripAndTheCounts()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        Directory.Delete(app.ViewModel.Setup.Destinations[1].RootPath);
        await app.VerifyAsync();
        await app.ViewModel.TurnOffForThisRunCommand.ExecuteAsync(null);

        await app.ViewModel.CopyMissingCommand.ExecuteAsync(null);
        app.Settle();

        Assert.Equal("Backup 2 is not connected.", app.ViewModel.BackupQuestion?.Message);
        Assert.Null(FindStrip(app).Progress);
        Assert.Equal(["Backup 1"], FindStrip(app).Map!.Rows.Select(row => row.Destination.Name));
        Assert.Equal(["2", "1", "1", "0", "0"], ShownCounts(app));
        Assert.False(IsTextShown(app, OLD_LIST));
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public void MovingThroughManyLanes_ScrollsToTheCurrentOne(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 12);
        ParityStrip strip = FindStrip(app);
        ScrollViewer area = app.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(viewer => viewer.Name == "Strips");
        strip.Focus(NavigationMethod.Tab);
        app.Settle();
        area.Offset = default;
        Assert.True(LaneTop(12) > area.Viewport.Height, "The last lane does not need scrolling");

        for (int lane = 1; lane < 12; lane++)
        {
            Press(PhysicalKey.ArrowDown);
        }

        Assert.StartsWith("Backup 12: ", ToolTip.GetTip(strip) as string);
        Assert.InRange(LaneTop(12), 0, area.Viewport.Height - strip.LaneHeight);

        area.Offset = new Vector(0, area.Extent.Height);
        app.Settle();
        Assert.True(LaneTop(1) < 0, "The first lane does not need scrolling");
        for (int lane = 12; lane > 1; lane--)
        {
            Press(PhysicalKey.ArrowUp);
        }

        Assert.StartsWith("Backup 1: ", ToolTip.GetTip(strip) as string);
        Assert.InRange(LaneTop(1), 0, area.Viewport.Height - strip.LaneHeight);

        // The axis above the lanes is 29 high, and there is a gap of 2 between them.
        double LaneTop(int number) =>
            strip.TranslatePoint(new Point(0, 29 + ((number - 1) * (strip.LaneHeight + 2))), area)!.Value.Y;

        void Press(PhysicalKey key)
        {
            app.Window.KeyPressQwerty(key, RawInputModifiers.None);
            app.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            app.Settle();
        }
    }

    [AvaloniaFact]
    public async Task Dragging_ListsTheSelectedFilesAndNamesThem()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 100).ToArray();
        app.Engine.StatusOnBackup = (file, backup) => backup == 1 && file == 45 ? MediaStatus.Missing : MediaStatus.Verified;
        await app.VerifyAsync();
        Rect list = app.BoundsInWindow(FindStrip(app));

        Drag(app, 0.45, 0.55);

        ParityMapRange range = Assert.NotNull(app.ViewModel.SelectedRange);
        Assert.Equal(range, FindStrip(app).Selection);
        Assert.InRange(range.FileCount, 5, 20);
        Assert.Equal(range.FileCount, app.ViewModel.FilteredItems.Count);
        Assert.Equal(list, app.BoundsInWindow(FindStrip(app)));
        string expected = $"Showing only frames {range.FirstFileIndex + 1:0000} to {range.FirstFileIndex + range.FileCount:0000}";
        app.AssertFullyVisible(FindText(app, expected));
        app.AssertFullyVisible(FindText(app, "Do not format this card"));
        Assert.Equal((100, 99, 1), (app.ViewModel.TotalFiles, app.ViewModel.VerifiedCount, app.ViewModel.PartialCount));

        app.ViewModel.ActiveTab = "Missing";
        app.Settle();
        app.AssertFullyVisible(FindText(app, "No files match this filter."));

        app.Click("Clear");
        Assert.Null(FindStrip(app).Selection);
    }

    [AvaloniaFact]
    public async Task TheSelectedFile_IsMarkedInTheStrip()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();

        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
        app.Settle();

        Assert.Equal("DCIM/100EOSR5/IMG_0002.CR3", FindStrip(app).HighlightedFile?.SourceFile.RelativePath);
    }

    [AvaloniaTheory]
    [InlineData(5000)]
    [InlineData(150)]
    public async Task CellsFollowTheWidthOfTheWindow_AndTheSelectionStays(int fileCount)
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, fileCount).ToArray();
        await app.VerifyAsync();
        await WaitForCellsAsync(app);
        int wideCells = FindStrip(app).Map!.CellCount;
        Assert.InRange(wideCells, 150, 220);
        Drag(app, 0.3, 0.6);
        ParityMapRange? selection = app.ViewModel.SelectedRange;
        Assert.NotNull(selection);

        app.Window.Width = 960;
        app.Settle();
        await WaitForCellsAsync(app);

        Assert.InRange(FindStrip(app).Map!.CellCount, 90, 120);
        Assert.Equal(selection, app.ViewModel.SelectedRange);
        Assert.Equal(selection, FindStrip(app).Selection);
        Assert.Equal(selection.Value.FileCount, app.ViewModel.FilteredItems.Count);
        Assert.Same(app.ViewModel.AllItems[^1].Item, FindStrip(app).Map!.Files[^1]);

        app.Window.Width = 1440;
        app.Settle();
        await WaitForCellsAsync(app);
        Assert.Equal(wideCells, FindStrip(app).Map!.CellCount);
    }

    // Results that are gone must not come back from a map that was still being divided.
    [AvaloniaFact]
    public async Task InputsThatChangeWhileCellsAreDivided_LeaveNoOldStrip()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 20000).ToArray();
        await app.VerifyAsync();
        await WaitForCellsAsync(app);

        app.ViewModel.FitCardMap(50);
        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
        await Task.Delay(200, TestContext.Current.CancellationToken);
        app.Settle();

        Assert.Null(app.ViewModel.CardMap);
        AssertUnchecked(app, "Backup 1");
    }

    private static async Task ReportFinishedFilesAsync(MainWindowHarness app, params int[] fileIndexes)
    {
        app.Engine.ReportFinishedFiles(fileIndexes);
        while (FindStrip(app).Progress is not [{ Cells: not null }, ..])
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        app.Settle();
    }

    private static void AssertUnchecked(MainWindowHarness app, params string[] backups)
    {
        ParityStrip strip = FindStrip(app);
        app.AssertFullyVisible(strip);
        Assert.Equal(backups.Select(name => new ParityStripProgress(name)), strip.Progress);
        Assert.Equal(
            [StatusKind.NotChecked],
            strip.GetVisualDescendants().OfType<StatusMark>().Where(mark => mark.IsEffectivelyVisible).Select(mark => mark.Status));
    }

    internal static async Task WaitForCellsAsync(MainWindowHarness app)
    {
        ParityStrip strip = FindStrip(app);
        Stopwatch waited = Stopwatch.StartNew();
        while (strip.Map!.CellCount != Math.Min(strip.CellCapacity, strip.Map.Files.Count))
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), "The strip was not divided to fit its width.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
        }

        app.Settle();
    }

    private static void Drag(MainWindowHarness app, double from, double to)
    {
        Rect strip = app.BoundsInWindow(FindStrip(app));
        app.Window.MouseDown(At(from), MouseButton.Left);
        for (int step = 1; step <= 10; step++)
        {
            app.Window.MouseMove(At(from + ((to - from) * step / 10)));
        }

        app.Window.MouseUp(At(to), MouseButton.Left);
        app.Settle();

        Point At(double share) => new(strip.Left + (strip.Width * share), strip.Top + 45);
    }

    private static string[] ShownLegend(MainWindowHarness app) =>
        FindStrip(app).GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible)
            .Select(text => text.Text ?? string.Empty)
            .ToArray();

    private static ParityStrip FindStrip(MainWindowHarness app) => app.Find<ParityStrip>("Card by backup");

    private static string[] ShownCounts(MainWindowHarness app) => app.Window.GetVisualDescendants().OfType<RadioButton>()
        .Where(tab => tab.Classes.Contains("tab"))
        .SelectMany(tab => tab.GetVisualDescendants().OfType<TextBlock>())
        .Where(text => text.Classes.Contains("figures") && text.IsEffectivelyVisible)
        .Select(text => text.Text ?? string.Empty)
        .ToArray();

    private static bool IsTextShown(MainWindowHarness app, string text) => app.Window.GetVisualDescendants().OfType<TextBlock>()
        .Any(block => block.Text == text && block.IsEffectivelyVisible);

    private static TextBlock FindText(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == text && block.IsEffectivelyVisible);
}
