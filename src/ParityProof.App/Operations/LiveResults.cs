using System.Collections.Generic;
using System.Threading;
using ParityProof.Core.Models;

namespace ParityProof.App.Operations;

/// <summary>
/// The results of one check while they arrive from the engine. They are only there to be looked at: the verdict, the
/// counts and the reports use nothing but the final results.
/// </summary>
/// <remarks>
/// Every check has its own, so a late result of an old check cannot get into a new one. All members can be used from any
/// thread.
/// </remarks>
public sealed class LiveResults
{
    /// <summary>
    /// Adding more rows than this while the check runs would make the window slow, and nobody reads them all.
    /// </summary>
    public const int MAX_LISTED_PROBLEMS = 500;

    private readonly Lock _lock = new();
    private readonly List<VerificationResultItem> _newProblems = [];
    private PartialParityMap? _map;
    private IReadOnlyList<ParityMapRow>? _rows = [];
    private int _cellCount;
    private int _problemCount;

    /// <param name="cellCount">How many cells a lane of the parity strip has room for.</param>
    public LiveResults(IReadOnlyList<BackupDestination> backups, int cellCount)
    {
        Backups = backups;
        _cellCount = cellCount;
    }

    public IReadOnlyList<BackupDestination> Backups { get; }

    public bool HasProblems
    {
        get
        {
            lock (_lock)
            {
                return _problemCount > 0;
            }
        }
    }

    public void Add(VerificationProgress report)
    {
        lock (_lock)
        {
            if (_map is null && report.Files.Count > 0)
            {
                _map = new PartialParityMap(report.Files, Backups, _cellCount);
                _rows = null;
            }

            if (_map is null || report.FinishedFiles.Count == 0)
            {
                return;
            }

            _map.Add(report.FinishedFiles);
            _rows = null;
            foreach (FinishedFile file in report.FinishedFiles)
            {
                if (!file.Result.IsFullyVerified && ++_problemCount <= MAX_LISTED_PROBLEMS)
                {
                    _newProblems.Add(file.Result);
                }
            }
        }
    }

    public void SetCellCount(int cellCount)
    {
        lock (_lock)
        {
            _cellCount = cellCount;
            if (_map is not null)
            {
                _map.SetCellCount(cellCount);
                _rows = null;
            }
        }
    }

    /// <summary>
    /// Returns one row per backup, or none while the files on the card are not known. The list is the same one until
    /// there are new results.
    /// </summary>
    public IReadOnlyList<ParityMapRow> GetRows()
    {
        lock (_lock)
        {
            return _rows ??= _map!.CopyRows();
        }
    }

    /// <summary>
    /// Returns the files with a problem since the last call, in the order they were found. Those after the first
    /// <see cref="MAX_LISTED_PROBLEMS"/> of the check are left out.
    /// </summary>
    public IReadOnlyList<VerificationResultItem> TakeNewProblems()
    {
        lock (_lock)
        {
            VerificationResultItem[] problems = _newProblems.ToArray();
            _newProblems.Clear();
            return problems;
        }
    }
}
