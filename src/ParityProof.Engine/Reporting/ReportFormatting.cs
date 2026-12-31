using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Models;

namespace ParityProof.Engine.Reporting;

internal sealed record ReportDestination(string Id, string Label);

internal static class ReportFormatting
{
    public static string FormatHash(ulong hash) => $"0x{hash:X16}";

    public static string FormatHash(ulong? hash) => hash.HasValue ? FormatHash(hash.Value) : string.Empty;

    public static string GetDestinationLabel(VerificationSummary summary, FileMatchStatus status) =>
        summary.Backups?.Checked.FirstOrDefault(backup => backup.Id == status.DestinationId)?.Name ??
        (string.IsNullOrWhiteSpace(status.DestinationRootPath) ? status.DestinationId : status.DestinationRootPath);

    /// <summary>
    /// Every backup that the user has set up, with what the check did with it.
    /// </summary>
    public static IEnumerable<(BackupDestination Backup, string Coverage)> DescribeCoverage(BackupCoverage backups) =>
    [
        .. backups.Checked.Select(backup => (backup, "Checked")),
        .. backups.NotConnected.Select(backup => (backup, "Not connected")),
        .. backups.TurnedOff.Select(backup => (backup, "Turned off")),
    ];

    public static IReadOnlyList<ReportDestination> CollectDestinations(
        VerificationSummary summary,
        IReadOnlyList<VerificationResultItem> results)
    {
        List<ReportDestination> destinations = new();
        HashSet<string> seenIds = new(StringComparer.Ordinal);
        foreach (VerificationResultItem item in results)
        {
            foreach (KeyValuePair<string, FileMatchStatus> entry in item.DestinationStatuses)
            {
                if (seenIds.Add(entry.Key))
                {
                    destinations.Add(new ReportDestination(entry.Key, GetDestinationLabel(summary, entry.Value)));
                }
            }
        }

        return destinations;
    }
}
