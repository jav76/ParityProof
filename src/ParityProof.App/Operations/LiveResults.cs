using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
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
    /// Adding more rows than this while the check runs would make the window slow, and nobody reads them all. It counts for
    /// each status, so that many missing files never keep a corrupt one out of the list.
    /// </summary>
    public const int MAX_LISTED_PER_STATUS = 500;

    private readonly Lock _lock = new();
    private readonly Dictionary<FileOverallStatus, int> _problemCounts = [];
    private List<VerificationResultItem> _newProblems = [];
    private PartialParityMap? _map;
    private IReadOnlyList<ParityMapRow>? _rows = [];
    private int _cellCount;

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
                return _problemCounts.Count > 0;
            }
        }
    }

    /// <summary>
    /// There are more problems than <see cref="TakeNewProblems"/> will ever return.
    /// </summary>
    public bool AreProblemsLeftOut
    {
        get
        {
            lock (_lock)
            {
                return _problemCounts.Values.Any(count => count > MAX_LISTED_PER_STATUS);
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
            foreach (FinishedFile file in report.FinishedFiles.Where(file => !file.Result.IsFullyVerified))
            {
                FileOverallStatus status = file.Result.OverallStatus;
                int count = _problemCounts.GetValueOrDefault(status) + 1;
                _problemCounts[status] = count;
                if (count <= MAX_LISTED_PER_STATUS)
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
    /// Returns files with a problem that no earlier call has returned: the most serious ones first, then in the order they
    /// were found. The rest stays for the next call, except those after the first <see cref="MAX_LISTED_PER_STATUS"/>.
    /// </summary>
    public IReadOnlyList<VerificationResultItem> TakeNewProblems(int maxCount)
    {
        lock (_lock)
        {
            List<VerificationResultItem> problems = _newProblems
                .OrderBy(problem => problem.OverallStatus.ToStatusKind().GetProblemRank())
                .ToList();
            int count = Math.Min(maxCount, problems.Count);
            _newProblems = problems[count..];
            return problems[..count];
        }
    }
}
