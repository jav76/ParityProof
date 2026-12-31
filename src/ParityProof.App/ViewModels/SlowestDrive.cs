using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.App.Operations;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Finds the drive that is clearly slower than all others.
/// </summary>
/// <remarks>
/// A drive is named once its measured speed has been at most half of the next slowest speed for five seconds. The name
/// goes away once that has not been true for five seconds, or at once when another drive is slower. Drives without a
/// measured speed do not count, so a single measured drive is never named.
/// </remarks>
internal sealed class SlowestDrive
{
    private const double CLEARLY_SLOWER = 0.5;

    private static readonly TimeSpan _holdTime = TimeSpan.FromSeconds(5);

    private string? _namedId;
    private string? _candidateId;
    private TimeSpan _candidateSince;

    /// <param name="now">The reading of any clock that never goes back.</param>
    /// <returns>The drive to name, or null.</returns>
    public DriveReading? Update(IReadOnlyList<DriveReading> drives, TimeSpan now)
    {
        // A backup whose files were all checked before is not read at all. That is not slow.
        DriveReading[] measured = drives
            .Where(drive => drive.IsSpeedMeasured && drive.MegabytesPerSecond > 0)
            .OrderBy(drive => drive.MegabytesPerSecond)
            .ToArray();
        string? candidateId = measured.Length > 1 &&
            measured[0].MegabytesPerSecond <= measured[1].MegabytesPerSecond * CLEARLY_SLOWER
                ? measured[0].Id
                : null;
        if (candidateId != _candidateId)
        {
            _candidateId = candidateId;
            _candidateSince = now;
        }

        if (now - _candidateSince >= _holdTime)
        {
            _namedId = _candidateId;
        }

        return measured.Length > 1 && measured[0].Id == _namedId ? measured[0] : null;
    }
}
