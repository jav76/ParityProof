using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class MainWindowLayoutTests : MainWindowTest
{
    private const double ROW_HEIGHT = 32;
    private const int MINIMUM_VISIBLE_ROWS = 5;
    private const string LARGEST_TEXT_SCALE = "1.60";

    public static TheoryData<double, double, int> SupportedWindows => new()
    {
        { 960, 650, 0 },
        { 960, 650, 2 },
        { 960, 650, 5 },
        { 1440, 900, 0 },
        { 1440, 900, 2 },
        { 1440, 900, 5 }
    };

    [AvaloniaTheory]
    [MemberData(nameof(SupportedWindows))]
    public void VerifyButton_IsFullyVisible(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);

        app.AssertFullyVisible(app.Find<Button>("Verify Backups"));
    }

    [AvaloniaTheory]
    [MemberData(nameof(SupportedWindows))]
    public async Task AllActions_AreFullyVisibleWhenFilesNeedCopying(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Missing, 40).ToArray();
        await app.VerifyAsync();

        app.AssertFullyVisible(app.Find<Button>("Verify Backups"));
        app.AssertFullyVisible(app.Find<Button>("Scan for Duplicates"));
        if (backupCount > 0)
        {
            app.AssertFullyVisible(app.Find<Button>("Copy Unprotected Files"));
        }

        AssertFileListShowsEnoughRows(app);
    }

    [AvaloniaTheory]
    [InlineData(960, 650, 1)]
    [InlineData(960, 650, 5)]
    [InlineData(960, 800, 5)]
    [InlineData(1440, 900, 1)]
    [InlineData(1440, 900, 5)]
    public async Task WhileVerifying_PauseCancelAndTheFileListStayVisible(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);

        await app.StartVerifyingAsync();

        app.AssertFullyVisible(app.Find<Button>("Pause or Resume"));
        app.AssertFullyVisible(app.Find<Button>("Cancel Active Operation"));
        app.AssertFullyVisible(app.Window.GetVisualDescendants().OfType<ProgressBar>().Single(bar =>
            bar.IsEffectivelyVisible && AutomationProperties.GetName(bar) == "Overall Progress"));
        AssertFileListShowsEnoughRows(app);
    }

    // The list shrinks its columns to fit a narrow layout and never widens them again, so even one narrow layout pass
    // while the window opens would leave them cut off.
    [AvaloniaFact]
    public void FileColumns_KeepTheirWidthInAWideWindow()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);

        DataGridColumnHeader header = app.Window.GetVisualDescendants().OfType<DataGridColumnHeader>()
            .Single(columnHeader => columnHeader.Content as string == "File");
        Assert.Equal(180, header.Bounds.Width);
    }

    [AvaloniaFact]
    public async Task ShrinkingTheWindowWhileVerifying_KeepsTheFileListVisible()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 5);
        await app.StartVerifyingAsync();

        app.Window.Width = 960;
        app.Window.Height = 650;
        app.Settle();

        app.AssertFullyVisible(app.Find<Button>("Cancel Active Operation"));
        AssertFileListShowsEnoughRows(app);
    }

    [AvaloniaFact]
    public async Task FileList_CreatesOnlyTheRowsItShows()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 2000).ToArray();

        await app.VerifyAsync();

        Assert.InRange(app.Window.GetVisualDescendants().OfType<DataGridRow>().Count(), 1, 60);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtTheLargestTextScale_EveryControlCanBeReached(bool isRunning)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 5);
        app.ViewModel.SetTextScaleCommand.Execute(LARGEST_TEXT_SCALE);
        if (isRunning)
        {
            await app.StartVerifyingAsync();
        }

        app.Settle();
        List<Control> controls = app.Window.GetVisualDescendants().OfType<Control>()
            .Where(control => control is Button or TextBox or ComboBox
                && control.TemplatedParent is null
                && control.IsEffectivelyVisible)
            .ToList();
        Assert.True(controls.Count > 20, $"Only {controls.Count} controls were found");

        foreach (Control control in controls)
        {
            // A request stops at the first scroll area that moves, and settings are inside two of them.
            control.BringIntoView();
            app.Settle();
            control.BringIntoView();
            app.Settle();
            app.AssertFullyVisible(control);
        }
    }

    private static void AssertFileListShowsEnoughRows(MainWindowHarness app)
    {
        DataGridRowsPresenter rows = app.Window.GetVisualDescendants().OfType<DataGridRowsPresenter>().Single();
        double visibleRows = app.VisibleHeight(rows) / ROW_HEIGHT;
        Assert.True(visibleRows >= MINIMUM_VISIBLE_ROWS, $"Only {visibleRows:F1} rows are visible");
    }
}
