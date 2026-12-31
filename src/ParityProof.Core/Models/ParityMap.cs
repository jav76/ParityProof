using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Utils;

namespace ParityProof.Core.Models;

/// <summary>
/// Shows where on the card files are missing or damaged: one row of cells per backup, in the order the files were
/// shot. Every row covers the same files at the same cell index, so the rows line up.
/// </summary>
public sealed class ParityMap
{
    private const int MAX_AXIS_LABELS = 8;

    private readonly VerificationResultItem[] _files;

    private ParityMap(VerificationResultItem[] files, IReadOnlyList<BackupDestination> destinations, int cellCount)
    {
        int[] cellStarts = GetCellStarts(files.Length, cellCount);
        ParityMapRow[] rows = new ParityMapRow[destinations.Count];
        for (int index = 0; index < rows.Length; index++)
        {
            rows[index] = new ParityMapRow(destinations[index], BuildCells(files, destinations[index].Id, cellStarts));
        }

        _files = files;
        CellCount = cellStarts.Length;
        Rows = rows;
        AxisLabels = BuildAxisLabels(files, cellStarts);
    }

    /// <summary>
    /// The files by folder, then frame number, then name. Files without a frame number come last in their folder.
    /// </summary>
    public IReadOnlyList<VerificationResultItem> Files => _files;

    /// <summary>
    /// The number of cells in every row.
    /// </summary>
    public int CellCount { get; }

    /// <summary>
    /// One row per backup, in the order the backups were given.
    /// </summary>
    public IReadOnlyList<ParityMapRow> Rows { get; }

    /// <summary>
    /// Frame numbers at even steps. A step is left out when its cell starts with a file that has no frame number.
    /// </summary>
    public IReadOnlyList<ParityMapLabel> AxisLabels { get; }

    /// <param name="cellCount">
    /// The most cells to use per row. There are never more cells than files, and always at least one if there are files.
    /// </param>
    public static ParityMap Build(
        IReadOnlyList<VerificationResultItem> results,
        IReadOnlyList<BackupDestination> destinations,
        int cellCount) => new(FrameOrder.Sort(results), destinations, cellCount);

    /// <summary>
    /// Divides the same files into another number of cells. A <see cref="ParityMapRange"/> means the same files in both.
    /// </summary>
    public ParityMap WithCellCount(int cellCount) =>
        new(_files, Rows.Select(row => row.Destination).ToArray(), cellCount);

    /// <summary>
    /// Returns the digits at the end of the file's name, or an empty string if it does not end with a number.
    /// </summary>
    public string GetFrameNumber(int fileIndex) => FrameOrder.GetFrameNumber(Files[fileIndex].SourceFile.RelativePath);

    internal static int[] GetCellStarts(int fileCount, int cellCount)
    {
        int usedCells = Math.Min(Math.Max(cellCount, 1), fileCount);
        int[] starts = new int[usedCells];
        for (int cell = 0; cell < usedCells; cell++)
        {
            starts[cell] = (int)((long)cell * fileCount / usedCells);
        }

        return starts;
    }

    internal static ParityMapCell[] BuildCells(VerificationResultItem?[] files, string destinationId, int[] cellStarts)
    {
        ParityMapCell[] cells = new ParityMapCell[cellStarts.Length];
        for (int cell = 0; cell < cells.Length; cell++)
        {
            cells[cell] = BuildCell(files, destinationId, cellStarts, cell);
        }

        return cells;
    }

    /// <param name="files">Null for a file without any result yet.</param>
    internal static ParityMapCell BuildCell(
        VerificationResultItem?[] files,
        string destinationId,
        int[] cellStarts,
        int cell)
    {
        int start = cellStarts[cell];
        int end = cell + 1 < cellStarts.Length ? cellStarts[cell + 1] : files.Length;
        int verified = 0;
        int missing = 0;
        int corrupt = 0;
        foreach (VerificationResultItem? file in files.AsSpan(start, end - start))
        {
            if (file is null || !file.DestinationStatuses.TryGetValue(destinationId, out FileMatchStatus? match))
            {
                continue;
            }

            switch (match.Status)
            {
                case MediaStatus.Verified:
                    verified++;
                    break;
                case MediaStatus.Missing:
                    missing++;
                    break;
                case MediaStatus.Corrupt:
                    corrupt++;
                    break;
            }
        }

        return new ParityMapCell(
            FirstFileIndex: start,
            VerifiedCount: verified,
            MissingCount: missing,
            CorruptCount: corrupt,
            NotCheckedCount: end - start - verified - missing - corrupt);
    }

    private static List<ParityMapLabel> BuildAxisLabels(VerificationResultItem[] files, int[] cellStarts)
    {
        List<ParityMapLabel> labels = [];
        int step = Math.Max(1, (cellStarts.Length + MAX_AXIS_LABELS - 1) / MAX_AXIS_LABELS);
        for (int cell = 0; cell < cellStarts.Length; cell += step)
        {
            string frameNumber = FrameOrder.GetFrameNumber(files[cellStarts[cell]].SourceFile.RelativePath);
            if (frameNumber.Length > 0)
            {
                labels.Add(new ParityMapLabel(cell, frameNumber));
            }
        }

        return labels;
    }
}

public sealed record ParityMapRow(BackupDestination Destination, IReadOnlyList<ParityMapCell> Cells);

/// <summary>
/// A run of neighboring files in <see cref="ParityMap.Files"/> and how many have each status in one backup.
/// </summary>
/// <param name="NotCheckedCount">Files with no result for this backup.</param>
public readonly record struct ParityMapCell(
    int FirstFileIndex,
    int VerifiedCount,
    int MissingCount,
    int CorruptCount,
    int NotCheckedCount)
{
    public int FileCount => VerifiedCount + MissingCount + CorruptCount + NotCheckedCount;

    /// <summary>
    /// The most serious status in the cell, so one damaged file is never hidden by its neighbors.
    /// <see cref="MediaStatus.Pending"/> means that a file was not checked.
    /// </summary>
    public MediaStatus Status => this switch
    {
        { CorruptCount: > 0 } => MediaStatus.Corrupt,
        { MissingCount: > 0 } => MediaStatus.Missing,
        { NotCheckedCount: > 0 } => MediaStatus.Pending,
        { VerifiedCount: > 0 } => MediaStatus.Verified,
        _ => MediaStatus.Pending
    };
}

/// <summary>
/// A run of neighboring files in <see cref="ParityMap.Files"/>. It stays valid when the same files are divided into
/// another number of cells.
/// </summary>
public readonly record struct ParityMapRange(int FirstFileIndex, int FileCount);

/// <param name="FrameNumber">As written in the file name, with its leading zeros.</param>
public sealed record ParityMapLabel(int CellIndex, string FrameNumber);
