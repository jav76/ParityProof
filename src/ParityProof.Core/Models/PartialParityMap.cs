using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Utils;

namespace ParityProof.Core.Models;

/// <summary>
/// The cells of a <see cref="ParityMap"/> while its files are still being checked. They cover the same files as in the
/// final map. A file without a result counts as not checked.
/// </summary>
public sealed class PartialParityMap
{
    private readonly IReadOnlyList<BackupDestination> _destinations;
    private readonly VerificationResultItem?[] _files;
    private readonly int[] _positions;

    private int[] _cellStarts = [];
    private ParityMapCell[][] _cells = [];

    /// <param name="files">In the order that <see cref="FinishedFile.Index"/> refers to.</param>
    /// <param name="cellCount">As in <see cref="ParityMap.Build"/>.</param>
    public PartialParityMap(IReadOnlyList<MediaFile> files, IReadOnlyList<BackupDestination> destinations, int cellCount)
    {
        _destinations = destinations;
        _files = new VerificationResultItem?[files.Count];
        _positions = FrameOrder.GetPositions(files);
        SetCellCount(cellCount);
    }

    /// <summary>
    /// Updates only the cells of these files.
    /// </summary>
    public void Add(IReadOnlyList<FinishedFile> finishedFiles)
    {
        HashSet<int> changedCells = [];
        foreach (FinishedFile file in finishedFiles)
        {
            int position = _positions[file.Index];
            _files[position] = file.Result;
            changedCells.Add(FindCell(position));
        }

        foreach (int cell in changedCells)
        {
            for (int row = 0; row < _cells.Length; row++)
            {
                _cells[row][cell] = ParityMap.BuildCell(_files, _destinations[row].Id, _cellStarts, cell);
            }
        }
    }

    /// <summary>
    /// Divides the same files into another number of cells.
    /// </summary>
    public void SetCellCount(int cellCount)
    {
        _cellStarts = ParityMap.GetCellStarts(_files.Length, cellCount);
        _cells = _destinations.Select(destination => ParityMap.BuildCells(_files, destination.Id, _cellStarts)).ToArray();
    }

    /// <summary>
    /// Returns one row per backup, as it is now. Later results do not change it.
    /// </summary>
    public IReadOnlyList<ParityMapRow> CopyRows() =>
        _cells.Select((cells, row) => new ParityMapRow(_destinations[row], cells.ToArray())).ToArray();

    private int FindCell(int position)
    {
        int found = Array.BinarySearch(_cellStarts, position);
        return found >= 0 ? found : ~found - 1;
    }
}
