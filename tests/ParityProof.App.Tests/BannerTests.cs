using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class BannerTests : MainWindowTest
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

        await app.StartScanningDuplicatesAsync();

        Assert.False(IsTextShown(app, SAFE_HEADLINE));
        Assert.True(IsTextShown(app, "Duplicate scan in progress"));

        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await app.WaitUntilOperationEndsAsync();

        Assert.True(IsTextShown(app, SAFE_HEADLINE));
        Assert.False(IsTextShown(app, "Duplicate scan in progress"));
        Assert.True(IsTextShown(app, "Duplicate scan cancelled by user."));
    }

    [AvaloniaTheory]
    [InlineData(960, 650, 5)]
    [InlineData(1440, 900, 2)]
    public async Task Notice_IsShownNextToTheVerdictAndLeavesRoomForTheFiles(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Missing, 40).ToArray();
        await app.VerifyAsync();
        Assert.False(app.Window.GetVisualDescendants().OfType<Border>().Single(IsNotice).IsEffectivelyVisible);

        RemoveAnotherDrive(app);

        app.AssertFullyVisible(FindText(app, "Do not format this card"));
        app.AssertFullyVisible(FindText(app, "40 files are missing from every backup."));
        app.AssertFullyVisible(FindText(app, "Drive removed: /media/other-drive"));
        DataGridRowsPresenter rows = app.Window.GetVisualDescendants().OfType<DataGridRowsPresenter>().Single();
        double visibleRows = app.VisibleHeight(rows) / ROW_HEIGHT;
        Assert.True(visibleRows >= MINIMUM_VISIBLE_ROWS, $"Only {visibleRows:F1} rows are visible");

        app.Click("Dismiss");

        Assert.False(IsTextShown(app, "Drive removed: /media/other-drive"));
        Assert.True(IsTextShown(app, "Do not format this card"));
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
        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<Button>(), IsOpenReportShown);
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

    private static bool IsNotice(Border border) => border.Name == "NoticePanel";

    private static bool IsOpenReportShown(Button button) =>
        button.IsEffectivelyVisible && button.Command is not null && button.Content as string == "Open report";

    private static void RemoveAnotherDrive(MainWindowHarness app)
    {
        app.ViewModel.ApplyDriveNotification(new DriveNotificationEventArgs(
            "/media/other-drive",
            "OTHER",
            isRemovable: true,
            DriveEventType.Removed));
        app.Settle();
    }

    private static TextBlock FindText(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Text == text && block.IsEffectivelyVisible);

    private static bool IsTextShown(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>()
            .Any(block => block.Text == text && block.IsEffectivelyVisible);
}
