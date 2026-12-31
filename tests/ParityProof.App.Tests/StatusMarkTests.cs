using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class StatusMarkTests : MainWindowTest
{
    private const int MARK_WIDTH = 10;
    private const int MARK_HEIGHT = 16;
    private const double MINIMUM_SHAPE_DIFFERENCE = 0.2;

    [Theory]
    [InlineData(FileOverallStatus.Verified, StatusKind.Verified)]
    [InlineData(FileOverallStatus.Partial, StatusKind.Partial)]
    [InlineData(FileOverallStatus.Missing, StatusKind.Missing)]
    [InlineData(FileOverallStatus.Corrupt, StatusKind.Corrupt)]
    [InlineData((FileOverallStatus)99, StatusKind.NotChecked)]
    public void FileStatus_HasAKind(FileOverallStatus status, StatusKind expected)
    {
        Assert.Equal(expected, status.ToStatusKind());
    }

    [Theory]
    [InlineData(MediaStatus.Pending, StatusKind.NotChecked)]
    [InlineData(MediaStatus.Verified, StatusKind.Verified)]
    [InlineData(MediaStatus.Missing, StatusKind.Missing)]
    [InlineData(MediaStatus.Corrupt, StatusKind.Corrupt)]
    [InlineData((MediaStatus)99, StatusKind.NotChecked)]
    public void BackupStatus_HasAKind(MediaStatus status, StatusKind expected)
    {
        Assert.Equal(expected, status.ToStatusKind());
    }

    [AvaloniaTheory]
    [InlineData(StatusKind.NotChecked, "Not checked")]
    [InlineData(StatusKind.Verified, "Verified")]
    [InlineData(StatusKind.Partial, "Partial")]
    [InlineData(StatusKind.Missing, "Missing")]
    [InlineData(StatusKind.Corrupt, "Corrupt")]
    public void Status_IsNamedAlsoWithoutALabel(StatusKind status, string expected)
    {
        StatusMark mark = new() { Status = status };
        Window window = Show(mark);
        TextBlock label = mark.GetVisualDescendants().OfType<TextBlock>().Single();

        Assert.True(label.IsEffectivelyVisible);
        Assert.Equal(expected, label.Text);
        AssertAnnounced(expected, mark);

        mark.ShowLabel = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(label.IsEffectivelyVisible);
        AssertAnnounced(expected, mark);
        window.Close();
    }

    [AvaloniaFact]
    public void Status_IsNotCheckedUntilItIsSet()
    {
        Assert.Equal(StatusKind.NotChecked, new StatusMark().Status);
    }

    [AvaloniaFact]
    public void Marks_DifferInShapeAndColor()
    {
        StatusKind[] kinds = Enum.GetValues<StatusKind>();
        Dictionary<StatusKind, Rendering> renderings = kinds.ToDictionary(kind => kind, Render);
        for (int i = 0; i < kinds.Length; i++)
        {
            for (int j = i + 1; j < kinds.Length; j++)
            {
                Rendering first = renderings[kinds[i]];
                Rendering second = renderings[kinds[j]];
                double difference = first.Shape.Zip(second.Shape).Count(pixel => pixel.First != pixel.Second)
                    / (double)first.Shape.Length;
                Assert.True(difference >= MINIMUM_SHAPE_DIFFERENCE, $"{kinds[i]} and {kinds[j]} differ in only {difference:P0}");
                Assert.NotEqual(first.Color, second.Color);
            }
        }
    }

    [AvaloniaFact]
    public void Size_SetsTheHeightOfTheMark()
    {
        StatusMark mark = new() { Status = StatusKind.Corrupt, ShowLabel = false, Size = 2 * MARK_HEIGHT };
        Window window = Show(mark);

        Assert.Equal(new Size(2 * MARK_WIDTH, 2 * MARK_HEIGHT), mark.Bounds.Size);
        window.Close();
    }

    [AvaloniaFact]
    public async Task FileList_ShowsTheStatusOfEachFileAlsoAfterScrolling()
    {
        MainWindowHarness app = Open(1280, 900, backupCount: 1);
        app.Engine.Files = Enumerable.Range(0, 300)
            .Select(i => (i % 3) switch { 0 => MediaStatus.Missing, 1 => MediaStatus.Corrupt, _ => MediaStatus.Verified })
            .ToArray();
        await app.VerifyAsync();
        DataGrid list = app.Window.GetVisualDescendants().OfType<DataGrid>().First(grid => grid.IsEffectivelyVisible);

        AssertMarksMatchTheirFiles(list);
        list.ScrollIntoView(app.ViewModel.FilteredItems[^1], null);
        app.Settle();
        AssertMarksMatchTheirFiles(list);
        list.ScrollIntoView(app.ViewModel.FilteredItems[100], null);
        app.Settle();
        AssertMarksMatchTheirFiles(list);
    }

    private static void AssertMarksMatchTheirFiles(DataGrid list)
    {
        StatusMark[] marks = list.GetVisualDescendants().OfType<StatusMark>()
            .Where(mark => mark.IsEffectivelyVisible && mark.Parent is not BackupStatusCell)
            .ToArray();
        Assert.True(marks.Length > 3);
        Assert.All(marks, mark =>
        {
            string expected = Assert.IsType<MediaItemViewModel>(mark.DataContext).OverallStatus.ToString();
            Assert.Equal(expected, mark.GetVisualDescendants().OfType<TextBlock>().Single().Text);
            AssertAnnounced(expected, mark);
        });
    }

    private static void AssertAnnounced(string expected, StatusMark mark)
    {
        AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(mark);
        Assert.True(peer.IsControlElement());
        Assert.Equal(expected, peer.GetName());
        Assert.Empty(peer.GetChildren());
    }

    private static Rendering Render(StatusKind kind)
    {
        Window window = Show(new StatusMark { Status = kind, ShowLabel = false, Size = MARK_HEIGHT });
        window.Background = Brushes.Black;
        using WriteableBitmap frame = window.CaptureRenderedFrame()!;
        using ILockedFramebuffer buffer = frame.Lock();
        bool[] shape = new bool[MARK_WIDTH * MARK_HEIGHT];
        int strongest = 0;
        int color = 0;
        for (int y = 0; y < MARK_HEIGHT; y++)
        {
            for (int x = 0; x < MARK_WIDTH; x++)
            {
                int pixel = Marshal.ReadInt32(buffer.Address, (y * buffer.RowBytes) + (x * 4)) & 0xFFFFFF;
                int brightness = (pixel & 0xFF) + ((pixel >> 8) & 0xFF) + (pixel >> 16);
                shape[(y * MARK_WIDTH) + x] = brightness > 128;
                if (brightness > strongest)
                {
                    strongest = brightness;
                    color = pixel;
                }
            }
        }

        window.Close();
        return new Rendering(shape, color);
    }

    private static Window Show(StatusMark mark)
    {
        mark.HorizontalAlignment = HorizontalAlignment.Left;
        mark.VerticalAlignment = VerticalAlignment.Top;
        Window window = new() { Width = 200, Height = 100, Content = mark };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private sealed record Rendering(bool[] Shape, int Color);
}
