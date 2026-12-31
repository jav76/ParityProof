using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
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
    public void CheckButton_IsFullyVisible(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);

        app.AssertFullyVisible(app.Find<Button>("Check "));
    }

    [AvaloniaTheory]
    [MemberData(nameof(SupportedWindows))]
    public async Task AllActions_AreFullyVisibleWhenFilesNeedCopying(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Missing, 40).ToArray();
        await app.VerifyAsync();

        app.AssertFullyVisible(app.Find<Button>("Check "));
        if (backupCount > 0)
        {
            app.AssertFullyVisible(app.Find<Button>("Copy 40 files"));
            app.AssertFullyVisible(app.Find<Button>("Export report"));
            app.AssertFullyVisible(app.Find<ParityStrip>("Card by backup"));
            AssertFileListShowsEnoughRows(app);
        }

        app.ViewModel.ActiveTab = "Duplicates";
        app.Settle();
        app.AssertFullyVisible(app.Find<Button>("Scan for duplicates (Ctrl+D)"));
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
        AssertEmptyListHasRoom(app);
    }

    [AvaloniaTheory]
    [InlineData(960, 650, 2)]
    [InlineData(960, 650, 5)]
    [InlineData(960, 650, 9)]
    [InlineData(1440, 900, 9)]
    public async Task VerdictStripsAndActions_StayInPlaceWhileTheListScrollsAndIsFiltered(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 300).ToArray();
        app.Engine.StatusOnBackup = (file, backup) => file < 8 && backup > 0 ? MediaStatus.Missing : MediaStatus.Verified;
        app.Engine.SafetyStatus = OverallSafetyStatus.UnsafeToFormat;
        await app.VerifyAsync();
        TextBlock headline = app.Window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Do not format this card");
        Rect before = app.BoundsInWindow(headline);
        AssertAllVisible();
        AssertFileListShowsEnoughRows(app);

        DataGrid list = app.Window.GetVisualDescendants().OfType<DataGrid>().Single();
        list.ScrollIntoView(app.ViewModel.FilteredItems[^1], null);
        app.Settle();
        AssertAllVisible();

        app.ViewModel.ActiveTab = "Verified";
        app.ViewModel.SelectedRange = new ParityMapRange(100, 20);
        app.Settle();
        AssertAllVisible();

        void AssertAllVisible()
        {
            Assert.Equal(before, app.BoundsInWindow(headline));
            app.AssertFullyVisible(headline);
            Assert.True(headline.FontSize >= 34, $"The headline is only {headline.FontSize} px");
            app.AssertFullyVisible(app.Find<Button>("Copy 8 files"));
            app.AssertFullyVisible(app.Find<Button>("Check again"));
            Assert.True(app.VisibleHeight(app.Find<ParityStrip>("Card by backup")) > 100, "The strips have too little room");
        }
    }

    [AvaloniaTheory]
    [InlineData(650, 3, 32)]
    [InlineData(650, 4, 16)]
    [InlineData(900, 5, 32)]
    public async Task ManyLanes_AreThinnerInALowWindow(double height, int backupCount, double expectedHeight)
    {
        MainWindowHarness app = Open(1440, height, backupCount);
        app.Engine.Files = [MediaStatus.Verified];

        await app.VerifyAsync();

        Assert.Equal(expectedHeight, app.Find<ParityStrip>("Card by backup").LaneHeight);
        app.AssertFullyVisible(app.Find<ParityStrip>("Card by backup"));
    }

    [AvaloniaTheory]
    [InlineData("1.25")]
    [InlineData("1.50")]
    public async Task LargeText_ShowsTheVerdictAndTheNextActionWithoutScrolling(string scale)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 2);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Missing, 40).ToArray();
        await app.VerifyAsync();

        foreach (string text in new[]
            {
                "Do not format this card",
                "40 files are missing from every backup. Checked 2 backups: Backup 1 and Backup 2.",
                "Quick check of 40 files (1.75 GB) in 41 s."
            })
        {
            app.AssertFullyVisible(app.Window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == text));
        }

        app.AssertFullyVisible(app.Find<Button>("Copy 40 files"));
        app.AssertFullyVisible(app.Find<Button>("Export report"));
        app.AssertFullyVisible(app.Find<Button>("Check again"));

        TextBlock facts = app.Window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Name == "Facts");
        Assert.Single(facts.TextLayout.TextLines);
    }

    // The list shrinks its columns to fit a narrow layout and never widens them again, so even one narrow layout pass
    // while the window opens would leave them cut off.
    [AvaloniaFact]
    public async Task FileColumns_KeepTheirWidthInAWideWindow()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();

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
        AssertEmptyListHasRoom(app);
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
        Assert.True(controls.Count > 15, $"Only {controls.Count} controls were found");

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

    [AvaloniaTheory]
    [InlineData(960, 360, 280)]
    [InlineData(1440, 500, 540)]
    [InlineData(1700, 500, 600)]
    public void DraggedPanels_LeaveRoomForTheFileList(double windowWidth, double expectedSetup, double expectedInspector)
    {
        MainWindowHarness app = Open(windowWidth, 900, backupCount: 1);
        app.ViewModel.IsInspectorOpen = true;
        app.Settle();

        Drag(app, "Drag to resize controls sidebar", 600);
        Drag(app, "Drag to resize inspector width", -600);
        Assert.Equal((expectedSetup, expectedInspector), (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));

        Drag(app, "Drag to resize controls sidebar", -400);
        Drag(app, "Drag to resize inspector width", 400);
        Assert.Equal((240, 280), (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));
    }

    // The setup has only one width then. A drag that shows nothing must not change the saved width either.
    [AvaloniaTheory]
    [InlineData(960, 650, "1.10", 264)]
    [InlineData(960, 650, "1.25", 300)]
    [InlineData(1280, 800, "1.50", 360)]
    public void WithLargeText_TheSetupPanelCannotBeDragged(double width, double height, string scale, double expectedWidth)
    {
        MainWindowHarness app = Open(width, height, backupCount: 1);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        app.Settle();

        Drag(app, "Drag to resize controls sidebar", 60);

        Control setup = app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == "SetupColumn");
        Assert.Equal((expectedWidth, 300), (app.BoundsInWindow(setup).Width, app.ViewModel.SidebarWidth));

        app.ViewModel.ResetTextScaleCommand.Execute(null);
        app.Settle();
        Drag(app, "Drag to resize controls sidebar", 60);
        Assert.Equal((360, 360), (app.BoundsInWindow(setup).Width, app.ViewModel.SidebarWidth));
    }

    private static void Drag(MainWindowHarness app, string handleToolTip, double distance)
    {
        Border handle = app.Window.GetVisualDescendants().OfType<Border>()
            .Single(border => ToolTip.GetTip(border) as string == handleToolTip);
        Point start = app.BoundsInWindow(handle).Center;
        app.Window.MouseDown(start, MouseButton.Left);
        app.Window.MouseMove(start + new Point(distance, 0));
        app.Window.MouseUp(start + new Point(distance, 0), MouseButton.Left);
        app.Settle();
    }

    // As much room as for the smallest list with its column headers.
    private static void AssertEmptyListHasRoom(MainWindowHarness app)
    {
        ScrollViewer area = app.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(control => control.Name == "EmptyFileList");
        double visibleRows = app.VisibleHeight(area) / ROW_HEIGHT;
        Assert.True(visibleRows >= MINIMUM_VISIBLE_ROWS + 1, $"There is only room for {visibleRows:F1} rows");
    }

    private static void AssertFileListShowsEnoughRows(MainWindowHarness app)
    {
        DataGridRowsPresenter rows = app.Window.GetVisualDescendants().OfType<DataGridRowsPresenter>().Single();
        double visibleRows = app.VisibleHeight(rows) / ROW_HEIGHT;
        Assert.True(visibleRows >= MINIMUM_VISIBLE_ROWS, $"Only {visibleRows:F1} rows are visible");
    }
}
