using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class InspectorTests : MainWindowTest
{
    private const string LOADING = "Extracting preview...";
    private const string NO_PREVIEW = "No preview available";
    private const string PREVIEW = "preview image";

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DoubleClickingARow_LeavesTheInspectorOpenOnThatFile(bool isAlreadySelected)
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        if (isAlreadySelected)
        {
            app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[1];
            app.ViewModel.IsInspectorOpen = false;
        }

        app.DoubleClick(FindRow(app, "IMG_0002.CR3"));

        Assert.True(app.ViewModel.IsInspectorOpen);
        Assert.Equal("IMG_0002.CR3", app.ViewModel.SelectedMediaItem?.FileName);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DoubleClickingAColumnHeader_DoesNotChangeTheInspector(bool isOpen)
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[1];
        app.ViewModel.IsInspectorOpen = isOpen;
        app.Settle();

        app.DoubleClick(app.Window.GetVisualDescendants().OfType<DataGridColumnHeader>()
            .Single(header => header.Content as string == "File"));

        Assert.Equal(isOpen, app.ViewModel.IsInspectorOpen);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DoubleClickingBelowTheLastRow_DoesNotChangeTheInspector(bool isOpen)
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[1];
        app.ViewModel.IsInspectorOpen = isOpen;
        app.Settle();
        DataGridRow lastRow = FindRow(app, "IMG_0003.CR3");

        app.DoubleClick(app.BoundsInWindow(lastRow).BottomLeft + new Point(80, 40));

        Assert.Equal(isOpen, app.ViewModel.IsInspectorOpen);
    }

    [AvaloniaFact]
    public async Task PreviewArea_ShowsOneStateAtATime()
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[1];
        await WaitForPreviewAsync(app);

        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
        Assert.Equal(new[] { LOADING }, VisiblePreviewStates(app));

        await WaitForPreviewAsync(app);
        Assert.Equal(new[] { NO_PREVIEW }, VisiblePreviewStates(app));

        app.MediaDetails.KeepReading = true;
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[2];
        string filePath = app.ViewModel.FilteredItems[2].FullPath;
        app.MediaDetails.FinishMetadata(filePath, ExifMetadataInfo.Empty);
        app.Settle();
        app.MediaDetails.FinishPreview(filePath, CreatePreview());
        app.Settle();
        Assert.Equal(new[] { PREVIEW }, VisiblePreviewStates(app));
    }

    [AvaloniaFact]
    public async Task MovingToAnotherFile_ReplacesAPreviewThatIsOnTheScreen()
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        app.MediaDetails.KeepReading = true;
        WriteableBitmap[] previews = [CreatePreview(), CreatePreview()];
        for (int i = 0; i < previews.Length; i++)
        {
            MediaItemViewModel item = app.ViewModel.FilteredItems[i];
            app.ViewModel.SelectedMediaItem = item;
            app.Settle();
            app.MediaDetails.FinishMetadata(item.FullPath, ExifMetadataInfo.Empty);
            app.Settle();
            app.MediaDetails.FinishPreview(item.FullPath, previews[i]);
            app.Settle();
            Assert.Same(previews[i], FindPreview(app).Source);
        }

        app.ViewModel.SelectedMediaItem = null;

        Assert.Null(FindPreview(app).Source);
        app.Settle();
    }

    [AvaloniaFact]
    public async Task CloseButton_ClosesTheInspectorAndKeepsTheFile()
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[1];
        app.Settle();

        Point closeButton = app.BoundsInWindow(app.Find<Button>("Close Inspector")).Center;
        app.Window.MouseDown(closeButton, MouseButton.Left);
        app.Window.MouseUp(closeButton, MouseButton.Left);
        app.Settle();

        Assert.False(app.ViewModel.IsInspectorOpen);
        Assert.Equal("IMG_0002.CR3", app.ViewModel.SelectedMediaItem?.FileName);
        Assert.Equal("IMG_0002.CR3", app.ViewModel.Inspector.Item?.FileName);
    }

    [AvaloniaFact]
    public void Details_ShowTheFileAndItsCameraData()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.MediaDetails.KeepReading = true;
        MediaItemViewModel item = CreateFileWithEveryBackupResult();
        app.ViewModel.SelectedMediaItem = item;
        app.MediaDetails.FinishMetadata(item.FullPath, new ExifMetadataInfo(
            "Canon", "Canon EOS R5", "RF24-70mm F2.8 L IS USM", "2026:01:01 12:00:00", "8192 x 5464",
            "ISO 400", "1/250s", "f/2.8", "50mm", HasExif: true));
        app.Settle();

        Assert.Equal(
            [
                "IMG_0002.CR3",
                item.SizeFormatted,
                "DCIM/100EOSR5/IMG_0002.CR3",
                LOADING,
                "Backups",
                "Checksums of the file on the card",
                "Head", "0x1111222233334444",
                "Tail", "0x5555666677778888",
                "Deep", "0xAABBCCDDEEFF0011",
                "Camera and exposure",
                "Canon EOS R5",
                "RF24-70mm F2.8 L IS USM",
                "50mm • f/2.8 • 1/250s • ISO 400",
                "Captured: 2026:01:01 12:00:00",
                "Resolution: 8192 x 5464"
            ],
            app.Window.GetVisualDescendants().OfType<InspectorView>().Single().GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible && text.TemplatedParent is null && text.DataContext is InspectorViewModel)
                .Select(text => text.Text));
    }

    [AvaloniaFact]
    public async Task OpeningTheInspectorAgain_ReadsAFileWithoutAPreviewAgain()
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        MediaItemViewModel item = app.ViewModel.FilteredItems[1];
        app.ViewModel.SelectedMediaItem = item;
        await WaitForPreviewAsync(app);
        Assert.Equal([item.FullPath], app.MediaDetails.Files);
        Assert.Equal(InspectorState.NoPreview, app.ViewModel.Inspector.State);

        app.ViewModel.CloseInspectorCommand.Execute(null);
        app.Settle();
        Assert.Equal([item.FullPath], app.MediaDetails.Files);
        app.DoubleClick(FindRow(app, "IMG_0002.CR3"));

        Assert.True(app.ViewModel.IsInspectorOpen);
        Assert.Equal([item.FullPath, item.FullPath], app.MediaDetails.Files);
    }

    [AvaloniaFact]
    public void ScreenReaders_ReadTheDetailsWithoutAnUnnamedElementAroundThem()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.ShowInInspector(CreateFileWithEveryBackupResult());
        AutomationPeer view = ControlAutomationPeer.CreatePeerForElement(
            app.Window.GetVisualDescendants().OfType<InspectorView>().Single());

        Assert.False(view.IsControlElement());
        Assert.False(view.IsContentElement());
        Assert.NotEmpty(view.GetChildren());
    }

    [AvaloniaFact]
    public void Backups_ListTheProblemFirst()
    {
        MainWindowHarness app = Open(1440, 1200, backupCount: 1);

        app.ShowInInspector(CreateFileWithEveryBackupResult());

        Assert.Equal(
            ["Corrupt drive: Corrupt", "Missing drive: Missing", "Unread drive: Not checked", "Good drive: Verified", "Second good drive: Verified"],
            app.Window.GetVisualDescendants().OfType<StatusMark>()
                .Where(mark => mark.IsEffectivelyVisible && mark.DataContext is DestinationComparisonViewModel)
                .OrderBy(mark => app.BoundsInWindow(mark).Top)
                .Select(mark => $"{((DestinationComparisonViewModel)mark.DataContext!).DestinationName}: {mark.Label}"));
    }

    [AvaloniaFact]
    public void Checksums_SayWhetherTheyMatch()
    {
        MainWindowHarness app = Open(1440, 1200, backupCount: 1);

        app.ShowInInspector(CreateFileWithEveryBackupResult());

        StatusMark[] marks = app.Window.GetVisualDescendants().OfType<StatusMark>()
            .Where(mark => mark.IsEffectivelyVisible && mark.DataContext is HashComparisonRowViewModel)
            .OrderBy(mark => app.BoundsInWindow(mark).Top)
            .ToArray();
        Assert.Equal(["Match", "Differs", "Not compared", "Match", "Match", "Match"], marks.Select(mark => mark.Label));
        Assert.Equal(
            [StatusKind.Verified, StatusKind.Corrupt, StatusKind.NotChecked, StatusKind.Verified, StatusKind.Verified, StatusKind.Verified],
            marks.Select(mark => mark.Status));
        Assert.Equal(
            ["0x5555666677778888"],
            app.Window.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible && Grid.GetRow(text) == 1 && Grid.GetColumn(text) == 1 &&
                    text.DataContext is HashComparisonRowViewModel)
                .Select(text => text.Text));
        Assert.Single(app.Window.GetVisualDescendants().OfType<TextBlock>(), text =>
            text.Text == "Matched without comparing checksums." && text.IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("/ssd/DCIM/100EOSR5/IMG_0002.CR3")]
    public async Task DamagedFileBesideAGoodCopy_IsNamed(string? damagedPath)
    {
        MainWindowHarness app = await OpenWithThreeFilesAsync();
        FileMatchStatus match = new("ssd", "/ssd", MediaStatus.Verified, "/ssd/DCIM/100EOSR5/IMG_0002_1.CR3")
        {
            DifferingFilePath = damagedPath
        };
        app.ShowInInspector(new MediaItemViewModel(new VerificationResultItem(
            app.ViewModel.FilteredItems[1].Item.SourceFile,
            new Dictionary<string, FileMatchStatus> { [match.DestinationId] = match })));

        string?[] shown = app.Window.GetVisualDescendants().OfType<InspectorView>().Single()
            .GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible)
            .Select(text => text.Text)
            .ToArray();
        Assert.Contains(match.MatchedFilePath, shown);
        Assert.Equal(damagedPath is not null, shown.Any(text => text?.Contains("It may be damaged") == true));
        Assert.Equal(damagedPath is not null, shown.Contains(damagedPath));
    }

    /// <summary>
    /// The good backup comes first, as the engine may report it.
    /// </summary>
    internal static MediaItemViewModel CreateFileWithEveryBackupResult()
    {
        const ulong HEAD = 0x1111222233334444;
        const ulong TAIL = 0x5555666677778888;
        const ulong DEEP = 0xAABBCCDDEEFF0011;
        MediaFile file = new(
            "DCIM/100EOSR5/IMG_0002.CR3",
            "/no-such-card/DCIM/100EOSR5/IMG_0002.CR3",
            47_000_000,
            new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            MediaCategory.PhotoRaw,
            HEAD,
            TAIL,
            DEEP);
        FileMatchStatus[] results =
        [
            new("Good drive", "/good", MediaStatus.Verified, "/good/IMG_0002.CR3", null, HEAD, TAIL, DEEP),
            new("Missing drive", "/missing", MediaStatus.Missing, FailureReason: "No candidate matched head/tail checksum."),
            new("Second good drive", "/second", MediaStatus.Verified, "/second/IMG_0002.CR3"),
            new("Unread drive", "/unread", MediaStatus.Pending),
            new("Corrupt drive", "/corrupt", MediaStatus.Corrupt, "/corrupt/IMG_0002.CR3",
                "Checksum mismatch on head/tail chunks.", HEAD, 0x9999888877776666)
        ];
        return new MediaItemViewModel(new VerificationResultItem(file, results.ToDictionary(result => result.DestinationId)));
    }

    private async Task<MainWindowHarness> OpenWithThreeFilesAsync()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 3).ToArray();
        await app.VerifyAsync();
        return app;
    }

    private static async Task WaitForPreviewAsync(MainWindowHarness app)
    {
        while (app.ViewModel.Inspector.IsLoading)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        app.Settle();
    }

    private static WriteableBitmap CreatePreview() => new(new PixelSize(4, 3), new Vector(96, 96));

    private static Image FindPreview(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<InspectorView>().Single().GetVisualDescendants().OfType<Image>().Single();

    private static DataGridRow FindRow(MainWindowHarness app, string fileName) =>
        app.Window.GetVisualDescendants().OfType<DataGridRow>()
            .Single(row => row.IsVisible && row.DataContext is MediaItemViewModel item && item.FileName == fileName);

    private static string[] VisiblePreviewStates(MainWindowHarness app)
    {
        IEnumerable<string> messages = app.Window.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.Text is LOADING or NO_PREVIEW && text.IsEffectivelyVisible)
            .Select(text => text.Text!);
        IEnumerable<string> images = app.Window.GetVisualDescendants().OfType<Image>()
            .Where(image => image.Source is not null && image.IsEffectivelyVisible)
            .Select(_ => PREVIEW);
        return messages.Concat(images).ToArray();
    }
}
