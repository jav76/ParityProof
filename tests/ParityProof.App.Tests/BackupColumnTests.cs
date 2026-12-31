using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class BackupColumnTests : MainWindowTest
{
    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task EveryBackupOfTheCheck_HasAColumnAfterTheOverallStatus(int backupCount)
    {
        MainWindowHarness app = Open(1440, 900, backupCount);
        Assert.Equal(["Type", "File", "Size", "Status", "Folder"], GetHeaders(app));

        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();

        string[] backups = ["Backup 1", "Backup 2", "Backup 3", "Backup 4", "Backup 5"];
        Assert.Equal(["Type", "File", "Size", "Status", .. backups.Take(backupCount), "Folder"], GetHeaders(app));
    }

    [AvaloniaFact]
    public async Task EachCell_ShowsTheResultOfItsFileOnItsBackupAlsoAfterScrolling()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 300).ToArray();
        app.Engine.StatusOnBackup = (file, backup) => ((file + backup) % 4) switch
        {
            0 => MediaStatus.Missing,
            1 => MediaStatus.Corrupt,
            2 => null,
            _ => MediaStatus.Verified
        };
        await app.VerifyAsync();
        string[] onFirst = ["Missing", "Corrupt", "Not checked", "Verified"];
        string[] onSecond = ["Corrupt", "Not checked", "Verified", "Missing"];

        foreach (int index in new[] { 0, 299, 100 })
        {
            FindList(app).ScrollIntoView(app.ViewModel.FilteredItems[index], null);
            app.Settle();

            DataGridRow[] rows = FindRows(app);
            Assert.True(rows.Length > 5);
            Assert.All(rows, row =>
            {
                int file = app.ViewModel.FilteredItems.IndexOf(Assert.IsType<MediaItemViewModel>(row.DataContext));
                Assert.Equal(
                    [$"Backup 1: {onFirst[file % 4]}", $"Backup 2: {onSecond[file % 4]}"],
                    GetMarks(app, row).Select(GetAnnouncedName));
                Assert.Equal([onFirst[file % 4], onSecond[file % 4]], GetMarks(app, row).Select(GetVisibleLabel));
            });
        }
    }

    [AvaloniaFact]
    public void Cell_NeverKeepsTheStatusOfAnEarlierFile()
    {
        BackupStatusCell cell = new(new BackupDestination("dest_1", "Studio NAS", "/nas"));
        Window window = new() { Content = cell, Width = 200, Height = 60 };
        window.Show();

        Assert.Equal("Studio NAS: Not checked", GetAnnouncedName(cell.Child!));
        cell.DataContext = CreateFile(MediaStatus.Verified);
        Assert.Equal("Studio NAS: Verified", GetAnnouncedName(cell.Child!));
        cell.DataContext = CreateFile(MediaStatus.Missing);
        Assert.Equal("Studio NAS: Missing", GetAnnouncedName(cell.Child!));
        cell.DataContext = null;
        Assert.Equal("Studio NAS: Not checked", GetAnnouncedName(cell.Child!));
        window.Close();
    }

    [AvaloniaFact]
    public async Task BackupsWithTheSameFolderName_AreToldApart()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 0);
        string samsung = AddBackup(app, "Samsung T7", "Photos");
        AddBackup(app, "Studio NAS", "Photos");
        AddBackup(app, "Travel drive");
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.StatusOnBackup = (_, backup) => backup == 0 ? MediaStatus.Missing : MediaStatus.Verified;
        await app.VerifyAsync();

        Assert.Equal(["Samsung T7/Photos", "Studio NAS/Photos", "Travel drive"], GetHeaders(app)[4..^1]);
        Assert.Equal("Samsung T7/Photos", GetAnnouncedName(FindHeader(app, "Samsung T7/Photos")));
        Assert.Equal($"Samsung T7/Photos\n{samsung}", ToolTip.GetTip(
            FindHeader(app, "Samsung T7/Photos").GetVisualDescendants().OfType<BackupHeader>().Single()));
        Assert.Equal(
            ["Samsung T7/Photos: Missing", "Studio NAS/Photos: Verified", "Travel drive: Verified"],
            GetMarks(app, FindRows(app).Single()).Select(GetAnnouncedName));
        Assert.Equal(
            ["Samsung T7/Photos", "Studio NAS/Photos", "Travel drive"],
            app.ViewModel.AllItems.Single().DestinationComparisons.Select(backup => backup.DestinationName));
    }

    [AvaloniaFact]
    public async Task ClickingAHeader_PutsTheProblemsOfThatBackupFirst()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        MediaStatus?[] onSecond = [MediaStatus.Verified, null, MediaStatus.Missing, MediaStatus.Corrupt, MediaStatus.Missing];
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Verified, 5).ToArray();
        app.Engine.StatusOnBackup = (file, backup) => backup == 1 ? onSecond[file] : MediaStatus.Verified;
        await app.VerifyAsync();

        ClickHeader(app, "Backup 2");
        string[] problemsFirst = ["IMG_0004.CR3", "IMG_0003.CR3", "IMG_0005.CR3", "IMG_0002.CR3", "IMG_0001.CR3"];
        Assert.Equal(problemsFirst, GetFileNames(app));

        app.ViewModel.ActiveTab = "Partial";
        app.Settle();
        Assert.Equal(["IMG_0003.CR3", "IMG_0005.CR3"], GetFileNames(app));
        app.ViewModel.ActiveTab = "All";
        app.Settle();
        Assert.Equal(problemsFirst, GetFileNames(app));

        ClickHeader(app, "Backup 2");
        Assert.Equal(["IMG_0001.CR3", "IMG_0002.CR3", "IMG_0003.CR3", "IMG_0005.CR3", "IMG_0004.CR3"], GetFileNames(app));

        ClickHeader(app, "Backup 1");
        Assert.Equal(["IMG_0001.CR3", "IMG_0002.CR3", "IMG_0003.CR3", "IMG_0004.CR3", "IMG_0005.CR3"], GetFileNames(app));
    }

    [AvaloniaFact]
    public async Task Columns_FollowTheBackupsOfTheLastCheck()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Verified, MediaStatus.Verified];
        app.Engine.StatusOnBackup = (file, _) => file == 2 ? MediaStatus.Missing : MediaStatus.Verified;
        await app.VerifyAsync();
        ClickHeader(app, "Backup 1");
        Assert.Equal(["IMG_0003.CR3", "IMG_0001.CR3", "IMG_0002.CR3"], GetFileNames(app));

        app.ViewModel.Destinations[0].IsEnabled = false;
        app.Settle();
        Assert.Equal(["Type", "File", "Size", "Status", "Folder"], GetHeaders(app));

        await app.VerifyAsync();
        Assert.Equal(["Type", "File", "Size", "Status", "Backup 2", "Folder"], GetHeaders(app));
        Assert.Equal(["IMG_0001.CR3", "IMG_0002.CR3", "IMG_0003.CR3"], GetFileNames(app));

        app.ViewModel.Destinations[0].IsEnabled = true;
        AddBackup(app, "Backup 3");
        Assert.Equal(["Type", "File", "Size", "Status", "Folder"], GetHeaders(app));

        await app.VerifyAsync();
        Assert.Equal(["Type", "File", "Size", "Status", "Backup 1", "Backup 2", "Backup 3", "Folder"], GetHeaders(app));
    }

    [AvaloniaFact]
    public async Task MovedColumns_StayWhereTheyAreAfterANewCheck()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        FindList(app).Columns[^1].DisplayIndex = 0;
        app.Settle();
        Assert.Equal(["Folder", "Type", "File", "Size", "Status", "Backup 1", "Backup 2"], GetHeaders(app));

        await app.VerifyAsync();

        string[] headers = GetHeaders(app);
        Assert.Equal(["Folder", "Type", "File", "Size", "Status"], headers.Except(["Backup 1", "Backup 2"]));
        Assert.Equal(["Backup 1", "Backup 2"], headers.Intersect(["Backup 1", "Backup 2"]));
    }

    [AvaloniaFact]
    public async Task SortingByAnotherColumn_StaysAfterANewCheck()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Verified];
        await app.VerifyAsync();
        ClickHeader(app, "File");
        ClickHeader(app, "File");
        Assert.Equal(["IMG_0002.CR3", "IMG_0001.CR3"], GetFileNames(app));

        await app.VerifyAsync();

        Assert.Equal(["IMG_0002.CR3", "IMG_0001.CR3"], GetFileNames(app));
    }

    // The list view behind the table listens to the files forever. One more for each check would slow down every filter.
    [AvaloniaFact]
    public async Task ANewCheckOfTheSameBackups_KeepsTheListView()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        ClickHeader(app, "Backup 1");
        object view = FindList(app).CollectionView!;

        await app.VerifyAsync();

        Assert.Same(view, FindList(app).CollectionView);
        Assert.Empty(FindList(app).CollectionView!.SortDescriptions);
        Assert.Equal(["Type", "File", "Size", "Status", "Backup 1", "Backup 2", "Folder"], GetHeaders(app));
    }

    [AvaloniaFact]
    public async Task ColumnMenu_HidesAllBackupsAlsoAfterANewCheck()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        Button button = app.Find<Button>("Toggle Column Visibility");
        Flyout menu = Assert.IsType<Flyout>(button.Flyout);
        menu.ShowAt(button);
        app.Settle();
        CheckBox[] switches = Assert.IsAssignableFrom<Control>(menu.Content).GetVisualDescendants().OfType<CheckBox>().ToArray();
        Assert.Equal(["File Type", "File Name", "Size", "Status", "Backups", "Folder"], switches.Select(box => box.Content));
        CheckBox backups = switches.Single(box => box.Content as string == "Backups");

        backups.IsChecked = false;
        app.Settle();
        Assert.Equal(["Type", "File", "Size", "Status", "Folder"], GetHeaders(app));
        await app.VerifyAsync();
        Assert.Equal(["Type", "File", "Size", "Status", "Folder"], GetHeaders(app));

        backups.IsChecked = true;
        app.Settle();
        Assert.Equal(["Type", "File", "Size", "Status", "Backup 1", "Backup 2", "Folder"], GetHeaders(app));
        menu.Hide();
    }

    [AvaloniaTheory]
    [InlineData(960, 650, 1, true)]
    [InlineData(960, 650, 2, false)]
    [InlineData(960, 650, 3, false)]
    [InlineData(960, 650, 5, false)]
    [InlineData(1440, 900, 2, true)]
    [InlineData(1440, 900, 5, true)]
    public async Task EveryBackupStatus_IsReadableWithoutScrolling(double width, double height, int backupCount, bool hasLabels)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.StatusOnBackup = (_, _) => null;
        await app.VerifyAsync();

        AssertStatusesAreReadable(app, backupCount, hasLabels);
    }

    [AvaloniaFact]
    public async Task Tooltip_IsReachableOnTheWholeCell()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.StatusOnBackup = (_, _) => MediaStatus.Missing;
        await app.VerifyAsync();
        StatusMark mark = GetMarks(app, FindRows(app).Single())[0];
        Rect cell = app.BoundsInWindow(mark.FindAncestorOfType<DataGridCell>()!);
        Point insideTheSlot = app.BoundsInWindow(mark).TopLeft + new Point(6, 6);

        Assert.Equal("Backup 1: Missing", GetTooltipAt(app, insideTheSlot));
        Assert.Equal("Backup 1: Missing", GetTooltipAt(app, cell.TopLeft + new Point(4, 4)));
        Assert.Equal("Backup 1: Missing", GetTooltipAt(app, cell.BottomRight - new Point(6, 6)));
    }

    [AvaloniaTheory]
    [InlineData(960, "My Passport/Photos", "My Passport1/Photos")]
    [InlineData(960, "Photos_Backup_A", "Photos_Backup_B")]
    [InlineData(960, "Wedding Backup 1", "Wedding Backup 2")]
    [InlineData(960, "Wedding Backup", "Wedding Backup 2")]
    [InlineData(960, "Samsung T7 2025/Photos", "Samsung T7 2026/Photos", "Studio NAS 2025", "Studio NAS 2026", "Travel")]
    [InlineData(960, "Backup drive A 2025", "Backup drive A 2026", "Backup drive B 2025", "Backup drive B 2026", "Travel")]
    [InlineData(960, "SanDisk Extreme Pro 1TB", "SanDisk Extreme Pro 2TB", "SanDisk Extreme 1TB")]
    [InlineData(960, "2025-12-29 Wedding", "2025-12-30 Wedding", "2026-01-01 Wedding")]
    [InlineData(960, "WD Elements 4TB", "WD Elements 5TB", "WD My Book 4TB", "WD My Book 5TB")]
    [InlineData(1440, "Wedding photos of Anna and Ben, first backup", "Wedding photos of Anna and Ben, second backup")]
    public async Task ShownHeaders_TellTheBackupsApart(double width, params string[] backups)
    {
        MainWindowHarness app = Open(width, 900, backupCount: 0);
        foreach (string backup in backups)
        {
            AddBackup(app, backup.Split('/'));
        }

        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        Assert.Equal(backups, GetHeaders(app)[4..^1]);
        AssertShownHeadersDiffer(app, backups);

        // The arrow for the sort order must not take space from the name.
        foreach (string backup in backups)
        {
            ClickHeader(app, backup);
            AssertShownHeadersDiffer(app, backups);
        }
    }

    [AvaloniaFact]
    public async Task Labels_ComeBackWhenTheWindowGetsWiderAgain()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 3);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();
        AssertStatusesAreReadable(app, backupCount: 3, hasLabels: true);

        app.Window.Width = 960;
        app.Settle();
        AssertStatusesAreReadable(app, backupCount: 3, hasLabels: false);
        Assert.DoesNotContain(
            FindList(app).GetVisualDescendants().OfType<ScrollBar>(),
            bar => bar.Orientation == Orientation.Horizontal && bar.IsEffectivelyVisible);

        app.Window.Width = 1440;
        app.Settle();
        AssertStatusesAreReadable(app, backupCount: 3, hasLabels: true);
    }

    [AvaloniaFact]
    public async Task CopiedRows_ContainTheStatusOnEveryBackup()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 3);
        app.Engine.Files = [MediaStatus.Verified];
        MediaStatus?[] statuses = [MediaStatus.Verified, MediaStatus.Missing, null];
        app.Engine.StatusOnBackup = (_, backup) => statuses[backup];
        await app.VerifyAsync();
        FindRows(app).Single().Focus();
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems.Single();
        app.Settle();
        FindList(app).Focus();

        app.Window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);
        app.Settle();

        string? copied = await app.Window.Clipboard!.TryGetTextAsync();
        Assert.Contains("\"Verified\"\t\"Missing\"\t\"NotChecked\"\t\"DCIM/100EOSR5\"", copied);
    }

    private static void AssertStatusesAreReadable(MainWindowHarness app, int backupCount, bool hasLabels)
    {
        StatusMark[] marks = GetMarks(app, FindRows(app).First());
        Assert.Equal(backupCount, marks.Length);
        Assert.All(marks, mark =>
        {
            app.AssertFullyVisible(mark);
            Assert.Equal(hasLabels ? mark.Label : null, GetVisibleLabel(mark));
            Assert.Equal(GetAnnouncedName(mark), ToolTip.GetTip(mark.FindAncestorOfType<BackupStatusCell>()!));
        });
        Assert.All(GetHeaders(app)[4..^1], header => Assert.StartsWith("Backup ", header));
    }

    private static void AssertShownHeadersDiffer(MainWindowHarness app, string[] backups)
    {
        string[] shown = backups.Select(backup => GetShownText(app, FindHeader(app, backup))).ToArray();
        Assert.True(shown.Distinct().Count() == backups.Length, string.Join(" | ", shown));
        Assert.All(backups.Zip(shown), pair => Assert.True(
            pair.First == pair.Second || pair.Second.Contains('\u2026'), $"{pair.First} is cut to {pair.Second}"));
    }

    private static string GetShownText(MainWindowHarness app, DataGridColumnHeader header)
    {
        TextBlock name = header.GetVisualDescendants().OfType<TextBlock>().Single();
        app.AssertFullyVisible(name);
        Assert.All(name.TextLayout.TextLines, line => Assert.True(line.Width <= name.Bounds.Width + 1, name.Text));
        return string.Concat(name.TextLayout.TextLines
            .SelectMany(line => line.TextRuns)
            .Select(run => run.Text.ToString()));
    }

    private static string? GetTooltipAt(MainWindowHarness app, Point position) =>
        (app.Window.InputHitTest(position) as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .Select(ToolTip.GetTip)
            .FirstOrDefault(tip => tip is not null) as string;

    private static MediaItemViewModel CreateFile(MediaStatus status)
    {
        MediaFile file = new("IMG_0001.CR3", "/card/IMG_0001.CR3", 1024, DateTime.UtcNow, MediaCategory.PhotoRaw);
        return new MediaItemViewModel(new VerificationResultItem(
            file,
            new Dictionary<string, FileMatchStatus> { ["dest_1"] = new("dest_1", "/nas", status) }));
    }

    private static string AddBackup(MainWindowHarness app, params string[] folders)
    {
        string path = Directory.CreateDirectory(
            Path.Combine([Path.GetDirectoryName(app.CardDir)!, .. folders])).FullName;
        app.ViewModel.AddDestination(path);
        app.Settle();
        return path;
    }

    private static DataGrid FindList(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<DataGrid>().Single(grid => grid.Name == "FileList");

    private static string[] GetHeaders(MainWindowHarness app) => FindHeaders(app)
        .OrderBy(header => app.BoundsInWindow(header).Left)
        .Select(header => Assert.IsType<string>(header.Content))
        .ToArray();

    private static DataGridColumnHeader FindHeader(MainWindowHarness app, string name) =>
        FindHeaders(app).Single(header => header.Content as string == name);

    private static IEnumerable<DataGridColumnHeader> FindHeaders(MainWindowHarness app) =>
        FindList(app).GetVisualDescendants().OfType<DataGridColumnHeader>()
            .Where(header => header.IsEffectivelyVisible && header.Content is not null);

    private static void ClickHeader(MainWindowHarness app, string name)
    {
        Point center = app.BoundsInWindow(FindHeader(app, name)).Center;
        app.Window.MouseDown(center, MouseButton.Left);
        app.Window.MouseUp(center, MouseButton.Left);
        app.Settle();
    }

    private static DataGridRow[] FindRows(MainWindowHarness app) =>
        FindList(app).GetVisualDescendants().OfType<DataGridRow>()
            .Where(row => row.IsEffectivelyVisible)
            .OrderBy(row => app.BoundsInWindow(row).Top)
            .ToArray();

    private static string[] GetFileNames(MainWindowHarness app) =>
        FindRows(app).Select(row => Assert.IsType<MediaItemViewModel>(row.DataContext).FileName).ToArray();

    private static StatusMark[] GetMarks(MainWindowHarness app, DataGridRow row) =>
        row.GetVisualDescendants().OfType<StatusMark>()
            .Where(mark => mark.IsEffectivelyVisible && mark.Parent is BackupStatusCell)
            .OrderBy(mark => app.BoundsInWindow(mark).Left)
            .ToArray();

    private static string? GetVisibleLabel(StatusMark mark) =>
        mark.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(text => text.IsEffectivelyVisible)?.Text;

    private static string GetAnnouncedName(Control control) =>
        ControlAutomationPeer.CreatePeerForElement(control).GetName();
}
