using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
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

        app.ViewModel.InspectorThumbnail = new WriteableBitmap(new PixelSize(4, 3), new Vector(96, 96));
        Assert.Equal(new[] { PREVIEW }, VisiblePreviewStates(app));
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
        while (app.ViewModel.IsLoadingThumbnail)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        app.Settle();
    }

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
