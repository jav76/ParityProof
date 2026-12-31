using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed partial class ParityStripTests : IDisposable
{
    private const MediaStatus OK = MediaStatus.Verified;
    private const MediaStatus GONE = MediaStatus.Missing;
    private const MediaStatus BAD = MediaStatus.Corrupt;
    private const MediaStatus OPEN = MediaStatus.Pending;
    private const int FIRST_LANE_Y = 45;
    private const int LANE_PITCH = 34;

    private static readonly string[] BackupNames = ["Studio NAS", "Field SSD", "Vault", "Laptop", "Office"];

    private readonly ParityStrip _strip = new();
    private readonly Window _window;

    public ParityStripTests()
    {
        _window = new Window
        {
            Width = 600,
            Height = 300,
            Background = Brushes.Black,
            Content = _strip,
            RequestedThemeVariant = ThemeVariant.Dark
        };
    }

    [AvaloniaTheory]
    [InlineData(1, 5)]
    [InlineData(40, 2)]
    [InlineData(1000, 1)]
    [InlineData(1000, 3)]
    [InlineData(20000, 4)]
    [InlineData(20000, 5)]
    public void Click_SelectsExactlyTheFilesThatTheHoverTextNames(int fileCount, int backupCount)
    {
        ShowThatFits(CreateFiles(fileCount, backupCount), 400);
        int nextFile = 0;
        for (int x = 0; x < 400; x++)
        {
            Point position = new(x, FIRST_LANE_Y + ((backupCount - 1) * LANE_PITCH));
            _window.MouseMove(position);
            Match hover = CellTip().Match(GetTip() ?? string.Empty);
            if (!hover.Success)
            {
                continue;
            }

            _strip.Selection = null;
            _window.MouseDown(position, MouseButton.Left);
            _window.MouseUp(position, MouseButton.Left);

            Assert.Equal(BackupNames[backupCount - 1], hover.Groups["backup"].Value);
            int first = int.Parse(hover.Groups["first"].Value);
            int last = hover.Groups["last"].Success ? int.Parse(hover.Groups["last"].Value) : first;
            Assert.Equal(new ParityMapRange(first, last - first + 1), _strip.Selection);
            Assert.Contains($": {_strip.Selection!.Value.FileCount} ", GetTip());
            Assert.True(first == nextFile || last + 1 == nextFile, $"Files between {nextFile} and {first} cannot be reached");
            nextFile = last + 1;
        }

        Assert.Equal(fileCount, nextFile);
    }

    [AvaloniaTheory]
    [InlineData(7)]
    [InlineData(37)]
    [InlineData(100)]
    public void HoverText_ChangesExactlyWhereTheNextCellIsDrawn(int fileCount)
    {
        Show(Enumerable.Repeat(new[] { OK }, fileCount).ToArray());
        Color[,] pixels = Capture();
        Color verified = FindColor("StatusVerified");
        int[] drawnStarts = Enumerable.Range(1, 599)
            .Where(x => pixels[x, FIRST_LANE_Y] == verified && pixels[x - 1, FIRST_LANE_Y] != verified)
            .ToArray();

        List<int> hoverStarts = [];
        string? previous = null;
        for (int x = 0; x < 600; x++)
        {
            _window.MouseMove(new Point(x, FIRST_LANE_Y));
            string? tip = GetTip();
            if (tip != previous && tip is not null && CellTip().IsMatch(tip))
            {
                hoverStarts.Add(x);
            }

            previous = tip;
        }

        Assert.Equal(fileCount, drawnStarts.Length);
        Assert.Equal(drawnStarts, hoverStarts);
    }

    [AvaloniaFact]
    public void Drag_SelectsAllCellsBetweenPressAndRelease()
    {
        Show([[OK], [OK], [GONE], [OK], [OK], [OK]]);
        Point third = FindCell(0, "IMG_00002.CR3");
        Point fifth = FindCell(0, "IMG_00004.CR3");

        _window.MouseDown(third, MouseButton.Left);
        _window.MouseMove(fifth);

        Assert.Equal(new ParityMapRange(2, 3), _strip.Selection);
        Assert.Equal("Studio NAS, frames 00002 to 00004: 2 verified, 1 missing", GetTip());

        _window.MouseMove(new Point(0, 250));
        Assert.Equal(new ParityMapRange(0, 3), _strip.Selection);
        _window.MouseMove(new Point(599, 0));
        Assert.Equal(new ParityMapRange(2, 4), _strip.Selection);

        _window.MouseUp(new Point(599, 0), MouseButton.Left);
        _window.MouseMove(third);
        Assert.Equal(new ParityMapRange(2, 4), _strip.Selection);
    }

    [AvaloniaFact]
    public void Drag_ContinuesWithNewResultsAndStopsWithoutThem()
    {
        Show([[OK], [OPEN], [OPEN], [OPEN]]);
        Point first = FindCell(0, "IMG_00000.CR3");
        Point third = FindCell(0, "IMG_00002.CR3");
        _window.MouseDown(first, MouseButton.Left);

        _strip.Map = CreateMap([[OK], [OK], [GONE], [OPEN]]);
        Dispatcher.UIThread.RunJobs();
        _window.MouseMove(third);

        Assert.Equal(new ParityMapRange(0, 3), _strip.Selection);
        Assert.Equal("Studio NAS, frames 00000 to 00002: 2 verified, 1 missing", GetTip());

        _strip.Progress = [new ParityStripProgress("Studio NAS")];
        Dispatcher.UIThread.RunJobs();
        _window.MouseMove(first);

        Assert.Equal(new ParityMapRange(0, 3), _strip.Selection);
        Assert.Null(GetTip());
    }

    [AvaloniaFact]
    public void Press_OutsideTheCellsOrWithAnotherButton_SelectsNothing()
    {
        Show([[OK], [OK]]);
        Point cell = FindCell(0, "IMG_00000.CR3");

        foreach (Point position in new[] { new Point(3, cell.Y), new Point(599, cell.Y), new Point(cell.X, 5), new Point(cell.X, 90) })
        {
            _window.MouseDown(position, MouseButton.Left);
            _window.MouseUp(position, MouseButton.Left);
        }

        _window.MouseDown(cell, MouseButton.Right);
        _window.MouseUp(cell, MouseButton.Right);
        Assert.Null(_strip.Selection);
    }

    [AvaloniaFact]
    public void Keyboard_MovesExtendsSelectsAndClears()
    {
        Show([[OK, OK], [OK, GONE], [BAD, OK], [OK, OK], [OK, OK]]);
        Press(Key.Tab);
        Assert.True(_strip.IsFocused);
        Assert.Equal("Studio NAS, IMG_00000.CR3: 1 verified", GetTip());

        Press(Key.Right);
        Press(Key.Down);
        Assert.Equal("Field SSD, IMG_00001.CR3: 1 missing", GetTip());
        Assert.Null(_strip.Selection);

        Press(Key.Enter);
        Assert.Equal(new ParityMapRange(1, 1), _strip.Selection);

        Press(Key.Right, RawInputModifiers.Shift);
        Press(Key.Right, RawInputModifiers.Shift);
        Assert.Equal(new ParityMapRange(1, 3), _strip.Selection);
        Press(Key.Home, RawInputModifiers.Shift);
        Assert.Equal(new ParityMapRange(0, 2), _strip.Selection);
        Press(Key.End, RawInputModifiers.Shift);
        Assert.Equal(new ParityMapRange(1, 4), _strip.Selection);
        Press(Key.Enter);
        Assert.Equal(new ParityMapRange(1, 4), _strip.Selection);

        Press(Key.Escape);
        Assert.Null(_strip.Selection);

        Press(Key.Left);
        Press(Key.Up);
        Press(Key.Enter);
        Assert.Equal(new ParityMapRange(3, 1), _strip.Selection);
        Assert.Equal("Studio NAS, IMG_00003.CR3: 1 verified", GetTip());

        Press(Key.Home);
        Press(Key.Left, RawInputModifiers.Shift);
        Assert.Equal(new ParityMapRange(0, 1), _strip.Selection);
        Press(Key.End);
        Press(Key.Right);
        Press(Key.Enter);
        Assert.Equal(new ParityMapRange(4, 1), _strip.Selection);
        Assert.True(_strip.IsFocused);
    }

    [AvaloniaFact]
    public void Keyboard_ReadsTheTotalsOfALane()
    {
        Show([[GONE, OK], [OK, OK], [OK, OPEN]]);
        _window.MouseMove(new Point(3, FIRST_LANE_Y));
        Assert.Equal("Studio NAS: 2 verified, 1 missing", GetTip());
        Press(Key.Tab);

        Press(Key.Left);
        Assert.Equal("Studio NAS: 2 verified, 1 missing", GetTip());
        Press(Key.Left);
        Press(Key.Enter);
        Assert.Equal("Studio NAS: 2 verified, 1 missing", GetTip());
        Assert.Null(_strip.Selection);

        Press(Key.Down);
        Assert.Equal("Field SSD: 2 verified, 1 not checked", GetTip());
        Assert.StartsWith("Field SSD: 2 verified, 1 not checked", ControlAutomationPeer.CreatePeerForElement(_strip).GetName());

        Press(Key.Right);
        Assert.Equal("Field SSD, IMG_00000.CR3: 1 verified", GetTip());
        Press(Key.Left);
        Press(Key.F8);
        Assert.Equal("Studio NAS, IMG_00000.CR3: 1 missing", GetTip());
        Press(Key.Left);
        Press(Key.Right, RawInputModifiers.Shift);
        Assert.Equal(new ParityMapRange(0, 1), _strip.Selection);
    }

    [AvaloniaFact]
    public void Keyboard_ReadsHowFarACheckIs()
    {
        Show([[OK, OK], [GONE, OK]]);
        Press(Key.Tab);
        Press(Key.End);
        Press(Key.Enter);

        _strip.Progress = [CreateLive("Studio NAS", OK, OK, GONE, OPEN), new ParityStripProgress("Field SSD")];
        Dispatcher.UIThread.RunJobs();
        Assert.True(_strip.IsFocused);
        Assert.Equal("Studio NAS, check not finished: 2 verified, 1 missing, 1 not checked", GetTip());
        _strip.Progress = [CreateLive("Studio NAS", OK, OK, GONE, BAD), new ParityStripProgress("Field SSD")];
        Assert.Equal("Studio NAS, check not finished: 2 verified, 1 missing, 1 corrupt", GetTip());
        Press(Key.Down);
        Assert.Equal("Field SSD: not checked yet", GetTip());
        Press(Key.Up);

        int unusedKeys = 0;
        _window.KeyDown += (_, e) => unusedKeys += e.Handled ? 0 : 1;
        Press(Key.Right);
        Press(Key.F8);
        Press(Key.Enter);
        Press(Key.Escape);
        Assert.Equal(4, unusedKeys);
        Assert.Equal(new ParityMapRange(1, 1), _strip.Selection);

        _strip.Progress = null;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Studio NAS: 1 verified, 1 missing", GetTip());

        _strip.Map = null;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(GetTip());
    }

    [AvaloniaFact]
    public void Keyboard_ShowsTheCountsOfTheRangeThatItSelects()
    {
        Show([[OK, OK], [GONE, OK], [OK, OK]]);
        Press(Key.Tab);
        Press(Key.Right, RawInputModifiers.Shift);
        Assert.Equal("Studio NAS, frames 00000 to 00001: 1 verified, 1 missing", GetTip());
        Press(Key.Down);
        Assert.Equal("Field SSD, frames 00000 to 00001: 2 verified", GetTip());
        Press(Key.Right);
        Assert.Equal("Field SSD, IMG_00002.CR3: 1 verified", GetTip());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Enter_KeepsTheWholeRangeWhenMoreCellsFit(bool isSelectedFromTheEnd)
    {
        VerificationResultItem[] files = CreateFiles(20000, 1);
        _strip.Map = ParityMap.Build(files, CreateBackups(1), 100);
        _window.Show();
        Press(Key.Tab);
        Key direction = isSelectedFromTheEnd ? Key.Left : Key.Right;
        int start = isSelectedFromTheEnd ? 4 : 1;
        for (int move = 0; move < start; move++)
        {
            Press(Key.Right);
        }

        for (int move = 0; move < 3; move++)
        {
            Press(direction, RawInputModifiers.Shift);
        }

        Assert.Equal(new ParityMapRange(200, 800), _strip.Selection);

        _strip.Map = ParityMap.Build(files, CreateBackups(1), 200);
        Press(Key.Enter);

        Assert.Equal(new ParityMapRange(200, 800), _strip.Selection);
        Press(direction, RawInputModifiers.Shift);
        Assert.Equal(new ParityMapRange(isSelectedFromTheEnd ? 100 : 200, 900), _strip.Selection);
    }

    [AvaloniaFact]
    public void Enter_AfterMoreCellsFit_KeepsASelectedCellButSelectsOnlyTheCurrentOneOtherwise()
    {
        VerificationResultItem[] files = CreateFiles(20000, 1);
        _strip.Map = ParityMap.Build(files, CreateBackups(1), 100);
        _window.Show();
        Press(Key.Tab);
        Press(Key.Right);

        _strip.Map = ParityMap.Build(files, CreateBackups(1), 200);
        Press(Key.Enter);
        Assert.Equal(new ParityMapRange(200, 100), _strip.Selection);

        _strip.Map = ParityMap.Build(files, CreateBackups(1), 400);
        Press(Key.Enter);
        Assert.Equal(new ParityMapRange(200, 100), _strip.Selection);
    }

    [AvaloniaFact]
    public void Focus_CoversNoNameAndNoCell()
    {
        Show([[OK, OK], [OK, OK], [OK, OK], [OK, GONE]]);
        Color[,] before = Capture();
        int cellsLeft = FindCellColumns(before)[0];
        int lanesBottom = FIRST_LANE_Y + LANE_PITCH + 18;
        _window.MouseMove(new Point(0, 290));

        Press(Key.Tab);
        Color[,] after = Capture();

        // The outline of the first cell is up to 2 px outside it.
        Assert.True(_strip.IsFocused);
        AssertSamePixels(before, after, 0, cellsLeft - 2, 0, lanesBottom);
        AssertSamePixels(before, after, cellsLeft + 24 + 2, 600, 0, lanesBottom);

        Press(Key.Left);
        after = Capture();
        AssertSamePixels(before, after, 0, 600, FIRST_LANE_Y - 16, FIRST_LANE_Y + 11);
        AssertSamePixels(before, after, 0, 600, FIRST_LANE_Y + LANE_PITCH - 16, lanesBottom);
    }

    [AvaloniaFact]
    public void Keyboard_MarksTheCurrentCellOrName()
    {
        Show([[OK, OK], [OK, OK], [OK, OK]]);
        Color marked = FindColor("TextPrimary");
        int[] cells = FindCellColumns(Capture());
        Assert.False(IsOutlined(0) || IsOutlined(1));

        Press(Key.Tab);
        Assert.True(IsOutlined(0) && !IsOutlined(1));
        Press(Key.Right);
        Assert.True(!IsOutlined(0) && IsOutlined(1));
        Assert.Equal([0, 0], GetNameMarks());

        Press(Key.Down);
        Press(Key.Home);
        Press(Key.Left);
        Assert.False(IsOutlined(0) || IsOutlined(1));
        int[] marks = GetNameMarks();
        Assert.Equal(0, marks[0]);
        Assert.InRange(marks[1], 40, 70);

        bool IsOutlined(int cell)
        {
            Color[,] pixels = Capture();
            int left = cells[cell * 23];
            return pixels[left - 1, FIRST_LANE_Y] == marked &&
                pixels[left + 23, FIRST_LANE_Y] == marked &&
                pixels[left + 11, FIRST_LANE_Y - 17] == marked &&
                pixels[left + 11, FIRST_LANE_Y + 16] == marked;
        }

        int[] GetNameMarks()
        {
            Color[,] pixels = Capture();
            return [.. Enumerable.Range(0, 2).Select(lane =>
                Enumerable.Range(0, cells[0] - 5).Count(x => pixels[x, FIRST_LANE_Y + 15 + (lane * LANE_PITCH)] == marked))];
        }
    }

    [AvaloniaFact]
    public void Names_AreDrawnBesideTheirOwnLane()
    {
        VerificationResultItem[] files = [CreateFile("IMG_0001.CR3", [GONE, OK, BAD])];
        BackupDestination[] backups =
        [
            new("Studio NAS", "A", "/backup"),
            new("Field SSD", "Large backup drive", "/backup"),
            new("Vault", "Office", "/backup")
        ];
        _strip.Map = ParityMap.Build(files, backups, 1);
        _window.Show();
        Color[,] pixels = Capture();

        // A name ends where 10 empty columns follow. The space between two words is narrower.
        int[] widths = [.. Enumerable.Range(0, 3).Select(lane => Enumerable.Range(2, 200)
            .First(x => Enumerable.Range(x, 10).All(column =>
                Enumerable.Range(GetTop(lane), 32).All(y => pixels[column, y] == Colors.Black))))];

        Assert.InRange(widths[0], 3, 12);
        Assert.InRange(widths[1], 90, 140);
        Assert.InRange(widths[2], 25, 50);
        Assert.Contains(FindColor("StatusMissing"), GetColors(0));
        Assert.Contains(FindColor("StatusVerified"), GetColors(1));
        Assert.Contains(FindColor("StatusCorrupt"), GetColors(2));
    }

    [AvaloniaFact]
    public void Selection_IsDrawnAboveAndBelowItsCells()
    {
        Show([[OK, OK], [OK, OK], [OK, OK], [OK, OK], [OK, OK]]);
        int[] cells = FindCellColumns(Capture());
        int above = FIRST_LANE_Y - 19;
        int below = FIRST_LANE_Y + (2 * LANE_PITCH) - 14;
        Assert.Empty(FindBar(above));
        Assert.Empty(FindBar(below));

        _strip.Selection = new ParityMapRange(1, 3);

        // From the first column of the second cell to the last column of the fourth.
        int[] expected = Enumerable.Range(cells[23], cells[91] - cells[23] + 1).ToArray();
        Assert.Equal(expected, FindBar(above));
        Assert.Equal(expected, FindBar(below));

        int[] FindBar(int y)
        {
            Color[,] pixels = Capture();
            return Enumerable.Range(0, 600).Where(x => pixels[x, y] == FindColor("TextPrimary")).ToArray();
        }
    }

    [AvaloniaFact]
    public void FrameNumbers_AreDrawnAboveTheirCells()
    {
        Show(Enumerable.Repeat(new[] { OK }, 100).ToArray());
        Color[,] pixels = Capture();
        int[] text = Enumerable.Range(0, 600)
            .Where(x => Enumerable.Range(0, 18).Any(y => pixels[x, y] != Colors.Black))
            .ToArray();

        // A gap of 12 px or more separates the numbers.
        int[] starts = text.Where((x, index) => index == 0 || x - text[index - 1] >= 12).ToArray();
        string?[] tips = [.. starts.Select(x =>
        {
            _window.MouseMove(new Point(x, FIRST_LANE_Y));
            return GetTip();
        })];
        Assert.Equal(8, tips.Length);
        Assert.Equal("Studio NAS, IMG_00000.CR3: 1 verified", tips[0]);
        Assert.Equal("Studio NAS, IMG_00052.CR3: 1 verified", tips[4]);
        Assert.Equal("Studio NAS, IMG_00091.CR3: 1 verified", tips[7]);
    }

    [AvaloniaFact]
    public void Escape_WithoutASelection_IsLeftToTheWindow()
    {
        Show([[OK], [OK]]);
        int escapes = 0;
        _window.KeyDown += (_, e) => escapes += e.Key == Key.Escape && !e.Handled ? 1 : 0;
        Press(Key.Tab);
        Press(Key.Enter);

        Press(Key.Escape);
        Assert.Equal(0, escapes);
        Press(Key.Escape);
        Assert.Equal(1, escapes);
    }

    [AvaloniaFact]
    public void NextProblem_StopsOnceAtEveryGapAndStartsAgain()
    {
        Show([[OK, OK], [GONE, OK], [GONE, GONE], [BAD, GONE], [OK, OPEN], [OK, OK]]);
        Press(Key.Tab);

        string[] stops = Enumerable.Range(0, 6).Select(_ =>
        {
            Press(Key.F8);
            return GetTip()!;
        }).ToArray();

        Assert.Equal(
            [
                "Studio NAS, IMG_00001.CR3: 1 missing",
                "Field SSD, IMG_00002.CR3: 1 missing",
                "Studio NAS, IMG_00003.CR3: 1 corrupt",
                "Field SSD, IMG_00004.CR3: 1 not checked",
                "Studio NAS, IMG_00001.CR3: 1 missing",
                "Field SSD, IMG_00002.CR3: 1 missing"
            ],
            stops);

        Press(Key.Right, RawInputModifiers.Shift);
        Assert.Equal(new ParityMapRange(2, 2), _strip.Selection);
    }

    [AvaloniaFact]
    public void NextProblem_WithoutProblems_StaysInPlace()
    {
        Show([[OK], [OK], [OK]]);
        Press(Key.Tab);
        Press(Key.Right);
        Press(Key.F8);

        Assert.Equal("Studio NAS, IMG_00001.CR3: 1 verified", GetTip());
    }

    [AvaloniaFact]
    public void Tip_ClosesWhenThePointerAndTheFocusLeave()
    {
        Button other = new();
        _window.Content = null;
        _window.Content = new StackPanel { Children = { _strip, other } };
        Show([[OK], [OK]]);
        Point cell = FindCell(0, "IMG_00001.CR3");
        Assert.True(ToolTip.GetIsOpen(_strip));
        _window.MouseMove(new Point(cell.X, 290));
        Assert.False(ToolTip.GetIsOpen(_strip));

        _strip.Focus(NavigationMethod.Tab);
        Assert.True(ToolTip.GetIsOpen(_strip));
        other.Focus();
        Assert.False(ToolTip.GetIsOpen(_strip));
    }

    [AvaloniaFact]
    public void ScreenReaders_GetASummaryOfEveryLane()
    {
        Show([[OK, OK], [GONE, OK], [BAD, OK], [OK, OPEN]]);
        AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(_strip);
        Assert.Equal(
            ["Studio NAS: 2 verified, 1 missing, 1 corrupt", "Field SSD: 3 verified, 1 not checked"],
            GetLaneNames(peer));

        _strip.Map = CreateMap([[GONE, OK]]);
        Assert.Equal(["Studio NAS: 1 missing", "Field SSD: 1 verified"], GetLaneNames(peer));

        _strip.Map = CreateMap([[GONE]]);
        Assert.Equal(["Studio NAS: 1 missing"], GetLaneNames(peer));

        _strip.Progress = [CreateLive("Vault", OK, OK, OPEN), new ParityStripProgress("Laptop")];
        Assert.Equal(
            ["Vault, check not finished: 2 verified, 1 not checked", "Laptop: not checked yet"],
            GetLaneNames(peer));
    }

    [AvaloniaFact]
    public void ScreenReaders_AnnounceEveryMoveAndSelection()
    {
        Show([[OK], [GONE], [OK]]);
        AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(_strip);
        Press(Key.Tab);
        Assert.Equal("Studio NAS, IMG_00000.CR3: 1 verified", peer.GetName());
        Assert.Equal(AutomationLiveSetting.Polite, peer.GetLiveSetting());
        List<string?> announced = RecordNames(peer);

        Press(Key.Right);
        Press(Key.Right, RawInputModifiers.Shift);
        Press(Key.Right);
        Press(Key.Escape);
        Press(Key.Home);
        Press(Key.Left);
        _window.MouseDown(FindCell(0, "IMG_00001.CR3"), MouseButton.Left);

        Assert.Equal(
            [
                "Studio NAS, IMG_00001.CR3: 1 missing",
                "Studio NAS, IMG_00002.CR3: 1 verified. Selected: frames 00001 to 00002",
                "Studio NAS, IMG_00002.CR3: 1 verified",
                "Studio NAS, IMG_00000.CR3: 1 verified",
                "Studio NAS: 2 verified, 1 missing",
                "Studio NAS, IMG_00001.CR3: 1 missing. Selected: IMG_00001.CR3"
            ],
            announced);
        Assert.Equal(announced[^1], peer.GetName());
    }

    [AvaloniaFact]
    public void ScreenReaders_HearNewResultsOfTheCurrentCell()
    {
        Show([[OPEN], [OPEN]]);
        AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(_strip);
        Press(Key.Tab);
        Press(Key.Right);
        Assert.Equal("Studio NAS, IMG_00001.CR3: 1 not checked", peer.GetName());
        AutomationPeer lane = peer.GetChildren()[0];
        Assert.Equal("Studio NAS: 2 not checked", lane.GetName());
        List<string?> announced = RecordNames(peer);
        List<string?> laneNames = RecordNames(lane);

        _strip.Map = CreateMap([[OK], [OPEN]]);
        _strip.Map = CreateMap([[OK], [GONE]]);
        _strip.Progress = [CreateLive("Studio NAS", OK, OPEN)];
        _strip.Progress = [CreateLive("Studio NAS", OK, OK)];
        _strip.Progress = null;

        Assert.Equal(
            [
                "Studio NAS, IMG_00001.CR3: 1 missing",
                "Studio NAS, check not finished: 1 verified, 1 not checked",
                "Studio NAS: 1 verified, 1 missing"
            ],
            announced);
        Assert.Equal(
            [
                "Studio NAS: 1 verified, 1 not checked",
                "Studio NAS: 1 verified, 1 missing",
                "Studio NAS, check not finished: 1 verified, 1 not checked",
                "Studio NAS, check not finished: 2 verified",
                "Studio NAS: 1 verified, 1 missing"
            ],
            laneNames);
    }

    [AvaloniaFact]
    public void CellCapacity_FollowsTheWidthAndCanBeBound()
    {
        VerificationResultItem[] files = CreateFiles(20000, 2);
        Border owner = new();
        _strip.Bind(ParityStrip.SelectionProperty, new Binding(nameof(Border.Tag)) { Source = owner, Mode = BindingMode.TwoWay });
        ShowThatFits(files, 600);
        int narrow = _strip.CellCapacity;
        int changes = 0;
        _strip.PropertyChanged += (_, e) => changes += e.Property == ParityStrip.CellCapacityProperty ? 1 : 0;

        _window.Width = 1100;
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(narrow, 90, 110);
        Assert.Equal(narrow + 100, _strip.CellCapacity);
        Assert.Equal(1, changes);
        Assert.Equal(narrow, _strip.Map!.Rows[0].Cells.Count);

        _strip.Focus();
        Press(Key.End);
        Press(Key.Enter);
        ParityMapRange selection = Assert.IsType<ParityMapRange>(owner.Tag);
        Assert.Equal(20000, selection.FirstFileIndex + selection.FileCount);

        _strip.Map = ParityMap.Build(files, CreateBackups(2), _strip.CellCapacity);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(selection, _strip.Selection);
        Match cursor = CellTip().Match(GetTip()!);
        Assert.InRange(selection.FirstFileIndex, int.Parse(cursor.Groups["first"].Value), int.Parse(cursor.Groups["last"].Value));
        owner.Tag = null;
        Assert.Null(_strip.Selection);
    }

    [AvaloniaTheory]
    [InlineData(4)]
    [InlineData(100)]
    public void Lanes_CanBeReadWithoutColor(int fileCount)
    {
        MediaStatus[] statuses = [OK, GONE, BAD, OPEN];
        Show(Enumerable.Range(0, fileCount).Select(_ => statuses).ToArray());
        int[][] profiles = Enumerable.Range(0, 4).Select(GetFilledRows).ToArray();

        for (int first = 0; first < profiles.Length; first++)
        {
            for (int second = first + 1; second < profiles.Length; second++)
            {
                Assert.True(
                    profiles[first].Except(profiles[second]).Count() + profiles[second].Except(profiles[first]).Count() >= 4,
                    $"Shapes {first} and {second} look alike");
            }
        }
    }

    [AvaloniaFact]
    public void Colors_ComeFromTheStatusTokens()
    {
        Show([[OK, GONE, BAD, OPEN]]);

        Assert.Contains(FindColor("StatusVerified"), GetColors(0));
        Assert.Contains(FindColor("StatusMissing"), GetColors(1));
        Assert.Contains(FindColor("StatusCorrupt"), GetColors(2));
        Assert.Contains(FindColor("StatusNotChecked"), GetColors(3));
        Assert.DoesNotContain(FindColor("StatusVerified"), GetColors(1).Concat(GetColors(2)).Concat(GetColors(3)));
    }

    [AvaloniaFact]
    public void LiveResults_AreDrawnWithTheirStatusAndCannotBeSelected()
    {
        Show([[OK], [OK]]);
        _strip.Progress =
        [
            CreateLive("Studio NAS", OK),
            CreateLive("Field SSD", OPEN),
            CreateLive("Vault", GONE),
            CreateLive("Laptop", BAD),
            new ParityStripProgress("Office")
        ];
        Dispatcher.UIThread.RunJobs();

        Color verified = FindColor("StatusVerified");
        Assert.Contains(verified, GetColors(0));
        Assert.DoesNotContain(verified, GetColors(1));
        Assert.Contains(FindColor("StatusNotChecked"), GetColors(1));
        Assert.Contains(FindColor("StatusMissing"), GetColors(2));
        Assert.Contains(FindColor("StatusCorrupt"), GetColors(3));
        Assert.DoesNotContain(verified, GetColors(4));

        for (int x = 0; x < 600; x += 5)
        {
            _window.MouseMove(new Point(x, FIRST_LANE_Y));
            _window.MouseDown(new Point(x, FIRST_LANE_Y), MouseButton.Left);
            _window.MouseUp(new Point(x, FIRST_LANE_Y), MouseButton.Left);
            Assert.True(GetTip() is null or "Studio NAS, check not finished: 1 verified");
        }

        Assert.Null(_strip.Selection);
    }

    [AvaloniaTheory]
    [InlineData(GONE, "StatusMissing")]
    [InlineData(BAD, "StatusCorrupt")]
    [InlineData(OPEN, "StatusNotChecked")]
    public void OneProblemFile_StaysVisibleWhileTheCellsDoNotFit(MediaStatus status, string token)
    {
        MediaStatus[][] files = Enumerable.Range(0, 20000).Select(_ => new[] { OK }).ToArray();
        files[7001] = [status];
        Show(files, cellCount: 5000);

        Assert.Contains(FindColor(token), GetColors(0));
    }

    [AvaloniaFact]
    public void HighlightedFile_IsMarkedAboveItsCell()
    {
        VerificationResultItem[] files = CreateFiles(1000, 1);
        ShowThatFits(files, 600);
        Assert.Empty(FindMarkerColumns());

        _strip.HighlightedFile = files[700];

        int[] marker = FindMarkerColumns();
        Assert.InRange(marker.Length, 8, 14);
        _window.MouseMove(new Point((marker[0] + marker[^1]) / 2, FIRST_LANE_Y));
        Match tip = CellTip().Match(GetTip()!);
        Assert.InRange(700, int.Parse(tip.Groups["first"].Value), int.Parse(tip.Groups["last"].Value));

        _strip.HighlightedFile = CreateFiles(1, 1)[0];
        Assert.Empty(FindMarkerColumns());
    }

    [AvaloniaFact]
    public void Legend_ExplainsWhatTheLanesShow()
    {
        Show([[OK], [GONE]]);
        Assert.Equal(["Verified", "Missing", "Corrupt"], GetLegend());

        _strip.Map = CreateMap([[OK], [OPEN]]);
        Assert.Equal(["Verified", "Missing", "Corrupt", "Not checked"], GetLegend());

        _strip.Progress = [new ParityStripProgress("Studio NAS")];
        Assert.Equal(["Not checked"], GetLegend());

        // Also once every file is checked, because the verdict is still open.
        foreach (MediaStatus last in new[] { OPEN, OK })
        {
            _strip.Progress = [CreateLive("Studio NAS", OK, last), new ParityStripProgress("Field SSD")];
            Assert.Equal(
                ["Check not finished, results so far:", "Verified", "Missing", "Corrupt", "Not checked"],
                GetLegend());
        }

        _strip.Progress = null;
        Assert.Equal(["Verified", "Missing", "Corrupt", "Not checked"], GetLegend());
    }

    [AvaloniaFact]
    public void ChangeOfTheme_RepaintsTheLanes()
    {
        Show([[OK, GONE, BAD, OPEN]]);
        Assert.Contains(FindColor("StatusVerified"), GetColors(0));

        _window.RequestedThemeVariant = ThemeVariant.Light;
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(FindColor("StatusVerified", ThemeVariant.Light), GetColors(0));
        Assert.Contains(FindColor("StatusMissing", ThemeVariant.Light), GetColors(1));
        Assert.Contains(FindColor("StatusCorrupt", ThemeVariant.Light), GetColors(2));
        Assert.Contains(FindColor("StatusNotChecked", ThemeVariant.Light), GetColors(3));
        Assert.DoesNotContain(FindColor("StatusVerified"), GetColors(0));
    }

    [AvaloniaFact]
    public void NothingToShow_CannotBeFocusedOrSelected()
    {
        Show([]);
        Press(Key.Tab);
        Assert.Equal("Studio NAS: no files", GetTip());
        Press(Key.Enter);
        Assert.Null(_strip.Selection);
        _strip.Map = ParityMap.Build(CreateFiles(3, 1), [], 10);
        AssertInert();
        _strip.Map = null;
        AssertInert();
        Assert.Empty(GetLegend());
        Assert.Equal(0, _strip.DesiredSize.Height);
    }

    public void Dispose() => _window.Close();

    internal static ParityMap CreateMap(IEnumerable<(string Path, MediaStatus[] Statuses)> files, int cellCount)
    {
        VerificationResultItem[] items = files.Select(file => CreateFile(file.Path, file.Statuses)).ToArray();
        return ParityMap.Build(items, CreateBackups(items.Length == 0 ? 1 : items[0].DestinationStatuses.Count), cellCount);
    }

    private static ParityMap CreateMap(MediaStatus[][] files, int cellCount = 1000) =>
        CreateMap(files.Select((statuses, index) => (CreatePath(index), statuses)), cellCount);

    /// <summary>
    /// A lane of a running check with one file per cell.
    /// </summary>
    private static ParityStripProgress CreateLive(string backup, params MediaStatus[] statuses) => new(backup)
    {
        Cells = CreateMap(statuses.Select(status => new[] { status }).ToArray()).Rows[0].Cells
    };

    private static string CreatePath(int index) => $"DCIM/100EOSR5/IMG_{index:00000}.CR3";

    private static VerificationResultItem[] CreateFiles(int fileCount, int backupCount) => Enumerable.Range(0, fileCount)
        .Select(index => CreateFile(CreatePath(index), Enumerable.Repeat(OK, backupCount).ToArray()))
        .ToArray();

    private static VerificationResultItem CreateFile(string path, MediaStatus[] statuses) => new(
        new MediaFile(path, "/card/" + path, 1, default, MediaCategory.PhotoRaw),
        statuses.Select((status, index) => new FileMatchStatus(BackupNames[index], "/backup", status, null, null))
            .ToDictionary(status => status.DestinationId));

    private static BackupDestination[] CreateBackups(int count) =>
        BackupNames.Take(count).Select(name => new BackupDestination(name, name, "/backup")).ToArray();

    [GeneratedRegex(@"^(?<backup>[^,:]+), (frames (?<first>\d+) to (?<last>\d+)|IMG_(?<first>\d+)\.CR3): ")]
    private static partial Regex CellTip();

    private static Color FindColor(string token) => FindColor(token, ThemeVariant.Dark);

    private static Color FindColor(string token, ThemeVariant theme) =>
        Assert.IsType<SolidColorBrush>(Application.Current!.FindResource(theme, token)).Color;

    private void Show(MediaStatus[][] files, int cellCount = 1000)
    {
        _strip.Map = CreateMap(files, cellCount);
        _window.Show();
        Dispatcher.UIThread.RunJobs();
    }

    private void ShowThatFits(VerificationResultItem[] files, double width)
    {
        BackupDestination[] backups = CreateBackups(files[0].DestinationStatuses.Count);
        _window.Width = width;
        _strip.Map = ParityMap.Build(files, backups, 1);
        _window.Show();
        Dispatcher.UIThread.RunJobs();
        _strip.Map = ParityMap.Build(files, backups, _strip.CellCapacity);
        Dispatcher.UIThread.RunJobs();
    }

    private void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        _window.KeyPress(key, modifiers, PhysicalKey.None, null);
        _window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static List<string?> RecordNames(AutomationPeer peer)
    {
        List<string?> names = [];
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty)
            {
                names.Add(e.NewValue as string);
            }
        };
        return names;
    }

    private string? GetTip() => ToolTip.GetIsOpen(_strip) ? ToolTip.GetTip(_strip) as string : null;

    private Point FindCell(int lane, string file)
    {
        for (int x = 0; x < _window.Width; x++)
        {
            _window.MouseMove(new Point(x, FIRST_LANE_Y + (lane * LANE_PITCH)));
            if (GetTip()?.Contains($", {file}: ") == true)
            {
                return new Point(x + 2, FIRST_LANE_Y + (lane * LANE_PITCH));
            }
        }

        throw new InvalidOperationException($"{file} is not shown");
    }

    private void AssertInert()
    {
        Dispatcher.UIThread.RunJobs();
        Assert.False(_strip.Focusable);
        for (int x = 0; x < 600; x += 5)
        {
            _window.MouseDown(new Point(x, FIRST_LANE_Y), MouseButton.Left);
            _window.MouseUp(new Point(x, FIRST_LANE_Y), MouseButton.Left);
        }

        Assert.Null(_strip.Selection);
        Press(Key.Tab);
        Press(Key.Enter);
        Assert.Null(_strip.Selection);
        using WriteableBitmap frame = _window.CaptureRenderedFrame()!;
    }

    private string[] GetLegend()
    {
        Dispatcher.UIThread.RunJobs();
        return _strip.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible)
            .Select(text => text.Text!)
            .ToArray();
    }

    private static string[] GetLaneNames(AutomationPeer peer)
    {
        Dispatcher.UIThread.RunJobs();
        AutomationPeer[] lanes = peer.GetChildren().Where(child => child is not ControlAutomationPeer).ToArray();
        Assert.All(lanes, lane =>
        {
            Assert.True(lane.IsControlElement());
            Assert.Same(peer, lane.GetParent());
            Assert.True(lane.GetBoundingRectangle().Width > 0);
        });
        return lanes.Select(lane => lane.GetName()!).ToArray();
    }

    /// <returns>Every column in which a cell of the first lane is drawn as verified.</returns>
    private static int[] FindCellColumns(Color[,] pixels) => Enumerable.Range(0, pixels.GetLength(0))
        .Where(x => pixels[x, FIRST_LANE_Y] == FindColor("StatusVerified"))
        .ToArray();

    private static void AssertSamePixels(Color[,] before, Color[,] after, int left, int right, int top, int bottom)
    {
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                Assert.True(before[x, y] == after[x, y], $"{before[x, y]} became {after[x, y]} at {x}, {y}");
            }
        }
    }

    private int[] FindMarkerColumns()
    {
        Color[,] pixels = Capture();
        return Enumerable.Range(0, pixels.GetLength(0)).Where(x => pixels[x, 19] == FindColor("TextPrimary")).ToArray();
    }

    private HashSet<Color> GetColors(int lane)
    {
        Color[,] pixels = Capture();
        return Enumerable.Range(0, 32)
            .SelectMany(row => Enumerable.Range(70, 500).Select(x => pixels[x, GetTop(lane) + row]))
            .ToHashSet();
    }

    /// <returns>The rows of a lane, from 0 to 31, in which the middle of the first cell is clearly brighter than an empty slot.</returns>
    private int[] GetFilledRows(int lane)
    {
        _window.MouseMove(new Point(0, 290));
        int x = (int)FindFirstCellCenter(lane);
        Color[,] pixels = Capture();
        return Enumerable.Range(0, 32).Where(row => pixels[x, GetTop(lane) + row] is Color color && color.R + color.G + color.B > 200).ToArray();
    }

    private double FindFirstCellCenter(int lane)
    {
        Color[,] pixels = Capture();
        int y = GetTop(lane) + 16;
        int left = Enumerable.Range(60, 200).First(x => pixels[x, y] != Colors.Black && pixels[x - 1, y] == Colors.Black && pixels[x, y - 11] == pixels[x + 1, y - 11]);
        int right = Enumerable.Range(left, 40).First(x => pixels[x, y] == Colors.Black);
        return (left + right) / 2.0;
    }

    private static int GetTop(int lane) => FIRST_LANE_Y - 16 + (lane * LANE_PITCH);

    private Color[,] Capture()
    {
        Dispatcher.UIThread.RunJobs();
        using WriteableBitmap frame = _window.CaptureRenderedFrame()!;
        using ILockedFramebuffer buffer = frame.Lock();
        Color[,] pixels = new Color[buffer.Size.Width, buffer.Size.Height];
        for (int y = 0; y < buffer.Size.Height; y++)
        {
            for (int x = 0; x < buffer.Size.Width; x++)
            {
                int pixel = Marshal.ReadInt32(buffer.Address, (y * buffer.RowBytes) + (x * 4));
                pixels[x, y] = buffer.Format == PixelFormat.Bgra8888
                    ? Color.FromRgb((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel)
                    : Color.FromRgb((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
            }
        }

        return pixels;
    }
}
