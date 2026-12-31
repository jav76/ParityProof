using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class ParityMapTests
{
    private static readonly BackupDestination Studio = new("studio", "Studio NAS", "/studio");
    private static readonly BackupDestination Travel = new("travel", "Travel SSD", "/travel");

    [Fact]
    public void Files_MixedPhotosAndVideos_FollowTheFrameNumber()
    {
        AssertOrder(
            "DCIM/100CANON/IMG_4001.CR3",
            "DCIM/100CANON/MVI_4002.MP4",
            "DCIM/100CANON/IMG_4003.CR3");
    }

    [Fact]
    public void Files_NumberRollsOverInANewFolder_StayInFolderOrder()
    {
        AssertOrder(
            "DCIM/100CANON/IMG_9998.CR3",
            "DCIM/100CANON/IMG_9999.CR3",
            "DCIM/101CANON/IMG_0001.CR3",
            "DCIM/101CANON/IMG_0002.CR3");
    }

    [Fact]
    public void Files_WithoutANumber_ComeLastInTheirFolder()
    {
        AssertOrder(
            "100CANON/IMG_0002.CR3",
            "100CANON/IMG_0010",
            "100CANON/.0001",
            "100CANON/IMG_0001 copy.CR3",
            "100CANON/notes.txt",
            "101CANON/IMG_0001.CR3");
    }

    [Fact]
    public void Files_SameNumber_SortByFullName()
    {
        AssertOrder(
            "100CANON/IMG_0001.CR3",
            "100CANON/IMG_0001.JPG",
            "100CANON/MVI_0001.MP4",
            "100CANON/IMG_0002.CR3");
    }

    [Fact]
    public void Files_NumbersOfAnyLength_SortByValue()
    {
        AssertOrder(
            "clip0.mov",
            "clip9.mov",
            "clip0010.mov",
            "clip20261230120000123456789.mov",
            "clip100000000000000000000000000.mov");
    }

    [Fact]
    public void Files_FoldersThatDifferOnlyByCase_AreNotMixed()
    {
        AssertOrder(
            "DCIM/IMG_0001.JPG",
            "DCIM/IMG_0003.JPG",
            "dcim/IMG_0002.JPG",
            "dcim/IMG_0004.JPG");
    }

    [Theory]
    [InlineData(new[] { MediaStatus.Verified, MediaStatus.Verified }, MediaStatus.Verified)]
    [InlineData(new[] { MediaStatus.Verified, MediaStatus.Pending }, MediaStatus.Pending)]
    [InlineData(new[] { MediaStatus.Pending, MediaStatus.Missing, MediaStatus.Verified }, MediaStatus.Missing)]
    [InlineData(new[] { MediaStatus.Missing, MediaStatus.Corrupt, MediaStatus.Pending }, MediaStatus.Corrupt)]
    public void CellStatus_IsTheMostSeriousInTheCell(MediaStatus[] statuses, MediaStatus expected)
    {
        VerificationResultItem[] results = statuses
            .Select((status, index) => Result($"IMG_{index:D4}.CR3", (Studio, status)))
            .ToArray();

        ParityMapCell cell = Assert.Single(BuildRow(results, cellCount: 1).Cells);

        Assert.Equal(expected, cell.Status);
        Assert.Equal(statuses.Count(status => status == MediaStatus.Verified), cell.VerifiedCount);
        Assert.Equal(statuses.Count(status => status == MediaStatus.Missing), cell.MissingCount);
        Assert.Equal(statuses.Count(status => status == MediaStatus.Corrupt), cell.CorruptCount);
        Assert.Equal(statuses.Count(status => status == MediaStatus.Pending), cell.NotCheckedCount);
    }

    [Fact]
    public void CellStatus_BackupWithoutAResult_IsNotChecked()
    {
        VerificationResultItem[] results = [Result("IMG_0001.CR3", (Studio, MediaStatus.Verified))];

        ParityMap map = ParityMap.Build(results, [Studio, Travel], cellCount: 1);

        Assert.Equal(new ParityMapCell(0, 1, 0, 0, 0), Assert.Single(map.Rows[0].Cells));
        Assert.Equal(new ParityMapCell(0, 0, 0, 0, 1), Assert.Single(map.Rows[1].Cells));
        Assert.Equal(MediaStatus.Pending, map.Rows[1].Cells[0].Status);
    }

    [Fact]
    public void CellStatus_OneCorruptFileAmong20000_IsVisibleInItsBackupOnly()
    {
        const int CORRUPT_INDEX = 12_345;
        VerificationResultItem[] results = Enumerable.Range(0, 20_000)
            .Select(index => Result(
                $"DCIM/{100 + (index / 1_000)}CANON/IMG_{index % 1_000:D4}.CR3",
                (Studio, index == CORRUPT_INDEX ? MediaStatus.Corrupt : MediaStatus.Verified),
                (Travel, MediaStatus.Verified)))
            .ToArray();

        ParityMap map = ParityMap.Build(results, [Studio, Travel], cellCount: 200);

        ParityMapCell corrupt = Assert.Single(map.Rows[0].Cells, cell => cell.Status != MediaStatus.Verified);
        Assert.Equal(MediaStatus.Corrupt, corrupt.Status);
        Assert.Equal(1, corrupt.CorruptCount);
        Assert.InRange(CORRUPT_INDEX, corrupt.FirstFileIndex, corrupt.FirstFileIndex + corrupt.FileCount - 1);
        Assert.All(map.Rows[1].Cells, cell => Assert.Equal(MediaStatus.Verified, cell.Status));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 50)]
    [InlineData(7, 3)]
    [InlineData(7, 7)]
    [InlineData(7, 8)]
    [InlineData(1_169, 180)]
    [InlineData(20_000, 1)]
    [InlineData(20_000, 999)]
    [InlineData(5, 0)]
    [InlineData(5, -3)]
    public void Cells_AnyCellCount_HoldEveryFileOnceInEvenSizes(int fileCount, int cellCount)
    {
        VerificationResultItem[] results = NumberedResults(fileCount);

        ParityMap map = ParityMap.Build(results, [Studio, Travel], cellCount);

        IReadOnlyList<ParityMapCell> cells = map.Rows[0].Cells;
        Assert.Equal(Math.Clamp(cellCount, 1, fileCount), cells.Count);
        int nextFile = 0;
        foreach (ParityMapCell cell in cells)
        {
            Assert.Equal(nextFile, cell.FirstFileIndex);
            nextFile += cell.FileCount;
        }

        Assert.Equal(fileCount, nextFile);
        Assert.InRange(cells.Max(cell => cell.FileCount) - cells.Min(cell => cell.FileCount), 0, 1);
        Assert.Equal(
            cells.Select(cell => (cell.FirstFileIndex, cell.FileCount)),
            map.Rows[1].Cells.Select(cell => (cell.FirstFileIndex, cell.FileCount)));
    }

    [Fact]
    public void Build_NoFiles_KeepsARowPerBackupWithoutCells()
    {
        ParityMap map = ParityMap.Build([], [Studio, Travel], cellCount: 100);

        Assert.Empty(map.Files);
        Assert.Empty(map.AxisLabels);
        Assert.Equal([Studio, Travel], map.Rows.Select(row => row.Destination));
        Assert.All(map.Rows, row => Assert.Empty(row.Cells));
    }

    [Fact]
    public void Build_NoBackups_StillOrdersAndLabelsTheFiles()
    {
        ParityMap map = ParityMap.Build(NumberedResults(3), [], cellCount: 3);

        Assert.Empty(map.Rows);
        Assert.Equal(3, map.Files.Count);
        Assert.Equal(3, map.AxisLabels.Count);
    }

    [Fact]
    public void AxisLabels_ManyCells_AreEvenlySpacedAndKeepLeadingZeros()
    {
        ParityMap map = ParityMap.Build(NumberedResults(160), [Studio], cellCount: 80);

        Assert.Equal(
            [
                new ParityMapLabel(0, "0000"),
                new ParityMapLabel(10, "0020"),
                new ParityMapLabel(20, "0040"),
                new ParityMapLabel(30, "0060"),
                new ParityMapLabel(40, "0080"),
                new ParityMapLabel(50, "0100"),
                new ParityMapLabel(60, "0120"),
                new ParityMapLabel(70, "0140")
            ],
            map.AxisLabels);
    }

    [Fact]
    public void AxisLabels_FileWithoutANumber_HasNoLabel()
    {
        VerificationResultItem[] results =
        [
            Result("100CANON/IMG_0001.CR3"),
            Result("100CANON/notes.txt"),
            Result("101CANON/IMG_0002.CR3")
        ];

        ParityMap map = ParityMap.Build(results, [Studio], cellCount: 3);

        Assert.Equal([new ParityMapLabel(0, "0001"), new ParityMapLabel(2, "0002")], map.AxisLabels);
    }

    [Fact]
    public void WithCellCount_DividesTheSameFilesAndKeepsEveryStatus()
    {
        List<VerificationResultItem> results = Enumerable.Range(1, 100)
            .Select(number => Result($"100CANON/IMG_{number:0000}.CR3", (Studio, number == 73 ? MediaStatus.Missing : MediaStatus.Verified)))
            .Reverse()
            .ToList();
        ParityMap map = ParityMap.Build(results, [Studio], 10);
        Assert.Equal(10, map.CellCount);

        ParityMap fine = map.WithCellCount(50);

        Assert.Equal(50, fine.CellCount);
        Assert.Equal(map.Files, fine.Files);
        ParityMapRow row = Assert.Single(fine.Rows);
        Assert.Equal("Studio NAS", row.Destination.Name);
        Assert.Equal(50, row.Cells.Count);
        Assert.Equal(100, row.Cells.Sum(cell => cell.FileCount));
        ParityMapCell problem = Assert.Single(row.Cells, cell => cell.Status == MediaStatus.Missing);
        Assert.Equal((72, 1), (problem.FirstFileIndex, problem.MissingCount));
        Assert.Equal(100, map.WithCellCount(1000).CellCount);
    }

    private static void AssertOrder(params string[] expected)
    {
        VerificationResultItem[] reversed = expected.Reverse().Select(path => Result(path)).ToArray();

        ParityMap map = ParityMap.Build(reversed, [Studio], cellCount: 1);

        Assert.Equal(expected, map.Files.Select(file => file.SourceFile.RelativePath));
    }

    private static ParityMapRow BuildRow(VerificationResultItem[] results, int cellCount) =>
        Assert.Single(ParityMap.Build(results, [Studio], cellCount).Rows);

    private static VerificationResultItem[] NumberedResults(int count) =>
        Enumerable.Range(0, count)
            .Select(index => Result($"DCIM/100CANON/IMG_{index:D4}.CR3", (Studio, MediaStatus.Verified)))
            .ToArray();

    private static VerificationResultItem Result(
        string relativePath,
        params (BackupDestination Destination, MediaStatus Status)[] statuses) =>
        new(
            new MediaFile(
                RelativePath: relativePath,
                FullPath: $"/card/{relativePath}",
                FileLength: 1024,
                LastWriteTimeUtc: DateTime.UnixEpoch,
                Category: MediaCategory.PhotoRaw),
            statuses.ToDictionary(
                entry => entry.Destination.Id,
                entry => new FileMatchStatus(entry.Destination.Id, entry.Destination.RootPath, entry.Status)));
}
