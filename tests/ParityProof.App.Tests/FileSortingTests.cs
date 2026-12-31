using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class FileSortingTests : MainWindowTest
{
    private static readonly (string Path, long Length, MediaStatus OnFirst, MediaStatus OnSecond)[] _files =
    [
        ("DCIM/102/B.CR3", 2 * 1024 * 1024, MediaStatus.Verified, MediaStatus.Verified),
        ("DCIM/100/D.CR3", 10 * 1024 * 1024, MediaStatus.Missing, MediaStatus.Missing),
        ("DCIM/103/A.CR3", 900 * 1024, MediaStatus.Verified, MediaStatus.Missing),
        ("DCIM/101/C.CR3", 5L * 1024 * 1024 * 1024, MediaStatus.Corrupt, MediaStatus.Verified)
    ];

    // Sorting by reflection works here but not in native builds, so a column that uses it must not pass.
    [AvaloniaFact]
    public async Task EveryColumnThatCanBeSorted_HasAComparer()
    {
        MainWindowHarness app = await OpenWithResultsAsync();
        DataGrid list = FindList(app);

        Assert.All(list.Columns, column =>
        {
            Assert.Equal(column.CustomSortComparer is not null, column.CanUserSort);
            Assert.True(string.IsNullOrEmpty(column.SortMemberPath), $"{column.Header} is sorted by reflection");
        });
        Assert.Equal(
            ["File", "Size", "Status", "Backup 1", "Backup 2", "Folder"],
            list.Columns.Where(column => column.CanUserSort).Select(column => column.Header));
    }

    [AvaloniaTheory]
    [InlineData("File", "ABCD")]
    [InlineData("Size", "ABDC")]
    [InlineData("Status", "CDAB")]
    [InlineData("Folder", "DCBA")]
    public async Task ClickingAHeader_SortsByThatColumnAndTurnsTheOrderAround(string header, string expected)
    {
        MainWindowHarness app = await OpenWithResultsAsync();
        Assert.Equal("CDAB", GetOrder(app));

        ClickHeader(app, header);
        Assert.Equal(expected, GetOrder(app));
        AssertOnlyArrow(app, header, ":sortascending");

        ClickHeader(app, header);
        Assert.Equal(string.Concat(expected.Reverse()), GetOrder(app));
        AssertOnlyArrow(app, header, ":sortdescending");
    }

    [AvaloniaFact]
    public async Task ClickingTheTypeHeader_ChangesNothing()
    {
        MainWindowHarness app = await OpenWithResultsAsync();
        ClickHeader(app, "Size");

        ClickHeader(app, "Type");

        Assert.Equal("ABDC", GetOrder(app));
        AssertOnlyArrow(app, "Size", ":sortascending");
    }

    [AvaloniaTheory]
    [InlineData("File")]
    [InlineData("Size")]
    [InlineData("Status")]
    [InlineData("Folder")]
    public async Task ANewCheck_ClearsTheSortingAndStartsWithTheProblems(string header)
    {
        MainWindowHarness app = await OpenWithResultsAsync();
        ClickHeader(app, header);
        ClickHeader(app, header);

        await app.VerifyAsync();

        Assert.Equal("CDAB", GetOrder(app));
        Assert.Empty(FindList(app).CollectionView!.SortDescriptions);
        Assert.DoesNotContain(FindHeaders(app), HasArrow);
    }

    [AvaloniaTheory]
    [InlineData("File", true)]
    [InlineData("File", false)]
    [InlineData("Size", true)]
    [InlineData("Size", false)]
    [InlineData("Status", true)]
    [InlineData("Status", false)]
    [InlineData("Folder", true)]
    [InlineData("Folder", false)]
    public async Task Sorting_KeepsTheSelectedFileAndLeavesTheInspectorAlone(string header, bool isInspectorOpen)
    {
        MainWindowHarness app = await OpenWithResultsAsync();
        MediaItemViewModel selected = app.ViewModel.AllItems[0];
        app.ViewModel.SelectedMediaItem = selected;
        app.ViewModel.IsInspectorOpen = isInspectorOpen;
        app.Settle();

        ClickHeader(app, header);

        Assert.Same(selected, app.ViewModel.SelectedMediaItem);
        Assert.Equal(isInspectorOpen, app.ViewModel.IsInspectorOpen);
    }

    private async Task<MainWindowHarness> OpenWithResultsAsync()
    {
        // Wide enough to reach every header next to an open inspector.
        MainWindowHarness app = Open(1900, 900, backupCount: 2);
        app.Engine.Files = _files.Select(file => file.OnFirst).ToArray();
        app.Engine.StatusOnBackup = (file, backup) => backup == 0 ? _files[file].OnFirst : _files[file].OnSecond;
        app.Engine.PathAndLength = file => (_files[file].Path, _files[file].Length);
        await app.VerifyAsync();
        return app;
    }

    private static string GetOrder(MainWindowHarness app) => string.Concat(FindList(app).GetVisualDescendants()
        .OfType<DataGridRow>()
        .Where(row => row.IsEffectivelyVisible)
        .OrderBy(row => app.BoundsInWindow(row).Top)
        .Select(row => Assert.IsType<MediaItemViewModel>(row.DataContext).FileName[0]));

    private static void AssertOnlyArrow(MainWindowHarness app, string expectedHeader, string expectedDirection)
    {
        DataGridColumnHeader header = Assert.Single(FindHeaders(app), HasArrow);
        Assert.Equal(expectedHeader, header.Content);
        Assert.Contains(expectedDirection, header.Classes);
        Assert.True(header.GetVisualDescendants().OfType<Control>().Single(part => part.Name == "SortIcon").IsEffectivelyVisible);
    }

    private static bool HasArrow(DataGridColumnHeader header) =>
        header.Classes.Contains(":sortascending") || header.Classes.Contains(":sortdescending");

    private static void ClickHeader(MainWindowHarness app, string name)
    {
        Point center = app.BoundsInWindow(FindHeaders(app).Single(header => header.Content as string == name)).Center;
        app.Window.MouseDown(center, MouseButton.Left);
        app.Window.MouseUp(center, MouseButton.Left);
        app.Settle();
    }

    private static IEnumerable<DataGridColumnHeader> FindHeaders(MainWindowHarness app) =>
        FindList(app).GetVisualDescendants().OfType<DataGridColumnHeader>()
            .Where(header => header.IsEffectivelyVisible && header.Content is not null);

    private static DataGrid FindList(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<DataGrid>().Single(grid => grid.Name == "FileList");
}
