using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class VerdictViewTests : MainWindowTest
{
    private const double ROW_HEIGHT = 32;
    private const int MINIMUM_VISIBLE_ROWS = 5;
    private const string SAFE_HEADLINE = "This card is safe to format";

    [AvaloniaFact]
    public async Task SafeVerdict_IsHiddenWhileADuplicateScanRunsAndComesBackAfterIt()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        Assert.True(IsTextShown(app, SAFE_HEADLINE));

        AssertVerdictArea(app, isOperation: false);

        await app.StartScanningDuplicatesAsync();

        AssertVerdictArea(app, isOperation: true);
        Assert.False(IsTextShown(app, SAFE_HEADLINE));
        Assert.True(IsTextShown(app, app.ViewModel.OperationStatusText));
        Assert.True(IsTextShown(app, "Duplicate scan in progress"));

        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await app.WaitUntilOperationEndsAsync();

        Assert.True(IsTextShown(app, SAFE_HEADLINE));
        AssertVerdictArea(app, isOperation: false);
        Assert.True(IsTextShown(app, "Duplicate scan cancelled by user."));
    }

    [AvaloniaTheory]
    [InlineData("verify")]
    [InlineData("duplicate-audit")]
    public async Task VerdictEdge_NeverShowsAVerdictWhileAnOperationRuns(string operation)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.WriteCardPhoto();
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        MainViewModel vm = app.ViewModel;
        List<IBrush?> edges = [];
        vm.PropertyChanged += (_, _) =>
        {
            if (vm.IsOperationActive)
            {
                edges.Add(((Border)FindNamed(app, "VerdictEdge")).BorderBrush);
            }
        };

        await (operation == "verify" ? vm.VerifyCommand : vm.ScanDuplicatesCommand).ExecuteAsync(null);
        app.Settle();

        Assert.NotEmpty(edges);
        Assert.All(edges, edge => Assert.Same(app.Window.FindResource(app.Window.ActualThemeVariant, "ControlAccent"), edge));
        AssertVerdictArea(app, isOperation: false);
    }

    [AvaloniaTheory]
    [InlineData(
        960,
        650,
        5,
        "40 files are missing from every backup. Checked 5 backups: Backup 1, Backup 2, Backup 3 and 2 more.")]
    [InlineData(1440, 900, 2, "40 files are missing from every backup. Checked 2 backups: Backup 1 and Backup 2.")]
    public async Task Notice_IsShownNextToTheVerdictAndLeavesRoomForTheFiles(
        double width,
        double height,
        int backupCount,
        string explanation)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Missing, 40).ToArray();
        await app.VerifyAsync();
        Assert.False(app.Window.GetVisualDescendants().OfType<Border>().Single(IsNotice).IsEffectivelyVisible);

        RemoveAnotherDrive(app);

        app.AssertFullyVisible(FindText(app, "Do not format this card"));
        app.AssertFullyVisible(FindText(app, explanation));
        app.AssertFullyVisible(FindText(app, "Drive removed: /media/other-drive"));
        DataGridRowsPresenter rows = app.Window.GetVisualDescendants().OfType<DataGridRowsPresenter>().Single();
        double visibleRows = app.VisibleHeight(rows) / ROW_HEIGHT;
        Assert.True(visibleRows >= MINIMUM_VISIBLE_ROWS, $"Only {visibleRows:F1} rows are visible");

        app.Click("Dismiss");

        Assert.False(IsTextShown(app, "Drive removed: /media/other-drive"));
        Assert.True(IsTextShown(app, "Do not format this card"));
    }

    [AvaloniaTheory]
    [InlineData(OverallSafetyStatus.SafeToFormat, "StatusVerified")]
    [InlineData(OverallSafetyStatus.PartiallyBackedUp, "StatusPartial")]
    [InlineData(OverallSafetyStatus.NotFullyChecked, "StatusPartial")]
    [InlineData(OverallSafetyStatus.UnsafeToFormat, "StatusMissing")]
    [InlineData(OverallSafetyStatus.NoMediaFound, "StatusNotChecked")]
    public async Task VerdictEdge_ShowsTheVerdictUntilTheInputsChange(OverallSafetyStatus status, string expectedToken)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        AssertEdge(app, "StatusNotChecked");
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.SafetyStatus = status;

        await app.VerifyAsync();
        AssertEdge(app, expectedToken);

        app.ViewModel.Setup.SourcePath = app.CardDir + "2";
        app.Settle();
        AssertEdge(app, "StatusNotChecked");
    }

    [AvaloniaTheory]
    [InlineData(NoticeSeverity.Info, "NOTE")]
    [InlineData(NoticeSeverity.Warning, "WARNING")]
    [InlineData(NoticeSeverity.Error, "ERROR")]
    public void NoticeSeverity_IsShownAsTextAndColor(NoticeSeverity severity, string label)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);

        app.ViewModel.Notice = new Notice(severity, "Something happened");
        app.Settle();

        Border panel = app.Window.GetVisualDescendants().OfType<Border>().Single(IsNotice);
        Assert.Equal(severity == NoticeSeverity.Warning, panel.Classes.Contains("warning"));
        Assert.Equal(severity == NoticeSeverity.Error, panel.Classes.Contains("error"));
        Assert.True(IsTextShown(app, label));
        Assert.False(FindNamed(app, "NoticeActionButton").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task LongNotice_IsCutToTwoLinesAndLeavesTheControlsInView()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 5);
        await app.StartVerifyingAsync();
        app.ViewModel.Notice = new Notice(NoticeSeverity.Error, "Not copied.");
        app.Settle();
        double oneLineHeight = FindText(app, "Not copied.").Bounds.Height;

        string message = string.Join(" ", Enumerable.Repeat("The drive did not answer.", 40));
        app.ViewModel.Notice = new Notice(NoticeSeverity.Error, message);
        app.Settle();

        TextBlock text = FindText(app, message);
        app.AssertFullyVisible(text);
        Assert.InRange(text.Bounds.Height, oneLineHeight * 1.5, oneLineHeight * 2.1);
        Assert.Equal(message, ToolTip.GetTip(text));
        app.AssertFullyVisible(app.Find<Button>("Dismiss notice"));
        app.AssertFullyVisible(app.Find<Button>("Pause or Resume"));
        app.AssertFullyVisible(app.Find<Button>("Cancel Active Operation"));
    }

    [AvaloniaFact]
    public void NoticeAction_RunsWhenClicked()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.ViewModel.Notice = new Notice(
            NoticeSeverity.Info,
            "Something happened",
            "Open report",
            app.ViewModel.DismissNoticeCommand);
        app.Settle();

        app.Click("Open report");

        Assert.False(app.ViewModel.HasNotice);
    }

    [AvaloniaTheory]
    [InlineData(0.4, "Super-Fast check of 2 files (89.6 MB) in less than 1 s.", VerificationMode.SuperFast)]
    [InlineData(41.7, "Quick check of 2 files (89.6 MB) in 41 s.", VerificationMode.Quick)]
    [InlineData(192, "Deep Probe check of 2 files (89.6 MB) in 3 min 12 s.", VerificationMode.Deep)]
    [InlineData(3900, "Full check of 2 files (89.6 MB) in 1 h 5 min.", VerificationMode.Full)]
    public async Task CheckDepth_IsPartOfTheVerdict(double seconds, string expected, VerificationMode mode)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Verified];
        app.Engine.Duration = TimeSpan.FromSeconds(seconds);
        app.ViewModel.Setup.SelectedMode = mode;

        await app.VerifyAsync();
        app.AssertFullyVisible(FindText(app, expected));

        app.ViewModel.Setup.ScanDuplicatesDuringVerification = true;
        Assert.True(IsTextShown(app, expected));
        app.ViewModel.Setup.Destinations[0].IsEnabled = false;
        app.Settle();
        Assert.False(IsTextShown(app, expected));
    }

    [AvaloniaFact]
    public async Task ExportMenu_OffersEveryFormatAndTheLastReport()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        Button export = app.Find<Button>("Export report");
        Assert.False(export.IsEffectivelyVisible);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        app.AssertFullyVisible(export);

        MenuFlyout menu = Assert.IsType<MenuFlyout>(export.Flyout);
        menu.ShowAt(export);
        app.Settle();
        MenuItem[] items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(["html", "csv", "json", null], items.Select(item => item.CommandParameter as string));
        Assert.All(items[..3], item =>
        {
            Assert.Same(app.ViewModel.ExportReportCommand, item.Command);
            Assert.True(item.IsEffectivelyEnabled);
        });
        Assert.False(items[3].IsVisible);
        menu.Hide();

        app.ViewModel.LastExportedReportPath = "/tmp/report.html";
        menu.ShowAt(export);
        app.Settle();
        Assert.True(items[3].IsVisible);
        Assert.Same(app.ViewModel.OpenLastReportCommand, items[3].Command);
        menu.Hide();

        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
        app.Settle();
        Assert.False(export.IsEffectivelyVisible);
        Assert.False(app.ViewModel.ExportReportCommand.CanExecute("html"));
    }

    private static bool IsNotice(Border border) => border.Name == "NoticePanel";

    private static Control FindNamed(MainWindowHarness app, string name) =>
        app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == name);

    private static void AssertVerdictArea(MainWindowHarness app, bool isOperation)
    {
        Assert.Equal(!isOperation, FindNamed(app, "VerdictPanel").IsEffectivelyVisible);
        Assert.Equal(isOperation, FindNamed(app, "OperationPanel").IsEffectivelyVisible);
        AssertEdge(app, isOperation ? "ControlAccent" : "StatusVerified");
    }

    private static void AssertEdge(MainWindowHarness app, string expectedToken)
    {
        IBrush? edge = ((Border)FindNamed(app, "VerdictEdge")).BorderBrush;
        Assert.Same(app.Window.FindResource(app.Window.ActualThemeVariant, expectedToken), edge);
    }

    private static void RemoveAnotherDrive(MainWindowHarness app)
    {
        app.Drives.Raise("/media/other-drive", DriveEventType.Removed);
        app.Settle();
    }

    private static TextBlock FindText(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Text == text && block.IsEffectivelyVisible);

    private static bool IsTextShown(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>()
            .Any(block => block.Text == text && block.IsEffectivelyVisible);
}
