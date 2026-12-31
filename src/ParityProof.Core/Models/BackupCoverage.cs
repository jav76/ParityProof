using System.Collections.Generic;

namespace ParityProof.Core.Models;

/// <summary>
/// The backups that the user has set up, by what a check did with them. All names are different.
/// </summary>
/// <param name="Checked">Every result is only about these.</param>
/// <param name="NotConnected">Should have been checked, but the user went on without them.</param>
/// <param name="TurnedOff">The user had turned these off before the check.</param>
public sealed record BackupCoverage(
    IReadOnlyList<BackupDestination> Checked,
    IReadOnlyList<BackupDestination> NotConnected,
    IReadOnlyList<BackupDestination> TurnedOff);
