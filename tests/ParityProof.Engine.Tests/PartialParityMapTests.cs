using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class PartialParityMapTests
{
    private static readonly BackupDestination[] Backups =
        [new("studio", "Studio NAS", "/studio"), new("travel", "Travel SSD", "/travel")];

    [Fact]
    public void Cells_WithoutResults_AreNotChecked()
    {
        PartialParityMap map = new(CreateFiles(5), Backups, cellCount: 2);

        Assert.Equal(["Studio NAS", "Travel SSD"], map.CopyRows().Select(row => row.Destination.Name));
        Assert.All(map.CopyRows(), row => Assert.Equal([new(0, 0, 0, 0, 2), new(2, 0, 0, 0, 3)], row.Cells));
    }

    // The engine reports files in its own order, which is not the one they were shot in.
    [Fact]
    public void Add_ChangesOnlyTheCellOfTheFile()
    {
        MediaFile[] files = CreateFiles(6).Reverse().ToArray();
        PartialParityMap map = new(files, Backups, cellCount: 3);

        map.Add([Finish(files, 0, MediaStatus.Verified, MediaStatus.Missing), Finish(files, 5, MediaStatus.Corrupt, MediaStatus.Verified)]);

        IReadOnlyList<ParityMapRow> rows = map.CopyRows();
        Assert.Equal([new(0, 0, 0, 1, 1), new(2, 0, 0, 0, 2), new(4, 1, 0, 0, 1)], rows[0].Cells);
        Assert.Equal([new(0, 1, 0, 0, 1), new(2, 0, 0, 0, 2), new(4, 0, 1, 0, 1)], rows[1].Cells);
        Assert.Equal([MediaStatus.Corrupt, MediaStatus.Pending, MediaStatus.Pending], rows[0].Cells.Select(cell => cell.Status));
        Assert.Equal([MediaStatus.Pending, MediaStatus.Pending, MediaStatus.Missing], rows[1].Cells.Select(cell => cell.Status));
    }

    [Fact]
    public void CopyRows_DoesNotChangeWithLaterResults()
    {
        MediaFile[] files = CreateFiles(1);
        PartialParityMap map = new(files, Backups, cellCount: 1);
        IReadOnlyList<ParityMapRow> before = map.CopyRows();

        map.Add([Finish(files, 0, MediaStatus.Verified, MediaStatus.Verified)]);

        Assert.Equal([new(0, 0, 0, 0, 1)], before[0].Cells);
        Assert.Equal([new(0, 1, 0, 0, 0)], map.CopyRows()[0].Cells);
    }

    [Theory]
    [InlineData(1, 200)]
    [InlineData(7, 3)]
    [InlineData(1169, 200)]
    [InlineData(1169, 1)]
    public void AllResultsInAnyOrder_GiveTheCellsOfTheFinalMap(int fileCount, int cellCount)
    {
        Random random = new(57);
        MediaStatus[] statuses = [MediaStatus.Verified, MediaStatus.Missing, MediaStatus.Corrupt];
        MediaFile[] files = CreateFiles(fileCount);
        random.Shuffle(files);
        FinishedFile[] finished = files
            .Select((_, index) => Finish(files, index, statuses[random.Next(3)], statuses[random.Next(3)]))
            .ToArray();
        ParityMap final = ParityMap.Build(finished.Select(file => file.Result).ToList(), Backups, cellCount);
        random.Shuffle(finished);

        PartialParityMap map = new(files, Backups, cellCount: 5);
        foreach (FinishedFile[] batch in finished.Chunk(50))
        {
            map.Add(batch);
            map.SetCellCount(cellCount);
        }

        IReadOnlyList<ParityMapRow> rows = map.CopyRows();
        Assert.Equal(final.Rows[0].Cells, rows[0].Cells);
        Assert.Equal(final.Rows[1].Cells, rows[1].Cells);
    }

    private static MediaFile[] CreateFiles(int count) => Enumerable.Range(1, count)
        .Select(number => new MediaFile($"DCIM/IMG_{number:0000}.JPG", $"/card/DCIM/IMG_{number:0000}.JPG", 1, default, MediaCategory.PhotoStandard))
        .ToArray();

    private static FinishedFile Finish(MediaFile[] files, int index, MediaStatus onStudio, MediaStatus onTravel) => new(
        index,
        new VerificationResultItem(files[index], new()
        {
            ["studio"] = new FileMatchStatus("studio", "/studio", onStudio),
            ["travel"] = new FileMatchStatus("travel", "/travel", onTravel)
        }));
}
