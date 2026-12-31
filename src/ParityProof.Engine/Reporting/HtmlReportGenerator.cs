using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;

namespace ParityProof.Engine.Reporting;

public sealed class HtmlReportGenerator : IReportGenerator
{
    // One mark per file on small cards. More marks than this cannot be told apart on a printed page.
    private const int MAX_STRIP_MARKS = 100;
    private const int STRIP_MARK_PITCH = 10;
    private const int STRIP_HEIGHT = 32;

    public string FileExtension => ".html";
    public string DisplayName => "HTML Audit Certificate";

    public async Task GenerateReportAsync(
        VerificationSummary summary,
        IReadOnlyList<VerificationResultItem> results,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        StringBuilder sb = new();

        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"UTF-8\">");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">");
        sb.AppendLine("  <title>ParityProof Audit Certificate</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine(ReportStyles.CSS);
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("  <div class=\"container\">");
        AppendVerdict(sb, summary);
        AppendBackups(sb, summary, results);
        AppendBackupFolders(sb, summary);

        sb.AppendLine("    <div class=\"meta-grid\">");
        sb.AppendLine($"      <div class=\"card\"><div>Source Path</div><div class=\"val\" style=\"font-size: 1rem; word-break: break-all;\">{WebUtility.HtmlEncode(summary.SourcePath)}</div></div>");
        sb.AppendLine($"      <div class=\"card\"><div>Total Files</div><div class=\"val\">{summary.TotalFiles:N0}</div></div>");
        sb.AppendLine($"      <div class=\"card\"><div>Total Size</div><div class=\"val\">{(summary.TotalBytes / (1024.0 * 1024.0 * 1024.0)):F2} GB</div></div>");
        sb.AppendLine($"      <div class=\"card\"><div>Verification Mode</div><div class=\"val\" style=\"font-size: 1.1rem;\">{summary.Mode}</div></div>");
        sb.AppendLine($"      <div class=\"card\"><div>Verified</div><div class=\"val\">{summary.FullyVerifiedFiles:N0}</div></div>");
        sb.AppendLine($"      <div class=\"card\"><div>Partial</div><div class=\"val\">{summary.PartiallyVerifiedFiles:N0}</div></div>");
        sb.AppendLine($"      <div class=\"card\"><div>Missing</div><div class=\"val\">{summary.MissingFiles:N0}</div></div>");
        sb.AppendLine($"      <div class=\"card\"><div>Corrupt</div><div class=\"val\">{summary.CorruptFiles:N0}</div></div>");
        if (summary.DuplicateAnalysis is not null)
        {
            sb.AppendLine($"      <div class=\"card\"><div>Duplicate Copies</div><div class=\"val\">{summary.DuplicateAnalysis.TotalDuplicateCopies:N0}</div></div>");
            sb.AppendLine($"      <div class=\"card\"><div>Reclaimable Space</div><div class=\"val\">{FormatBytes(summary.DuplicateAnalysis.TotalReclaimableBytes)}</div></div>");
            sb.AppendLine($"      <div class=\"card\"><div>Multi-Drive Redundant</div><div class=\"val\">{summary.DuplicateAnalysis.CrossDestinationRedundantFileCount:N0} files</div></div>");
        }
        sb.AppendLine("    </div>");

        AppendUnreadableFolders(sb, summary);
        AppendSkippedFileTypes(sb, summary);

        sb.AppendLine("    <h2>Media Verification Details</h2>");
        sb.AppendLine("    <table>");
        sb.AppendLine("      <thead>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <th>File</th>");
        sb.AppendLine("          <th>Size</th>");
        sb.AppendLine("          <th>Category</th>");
        sb.AppendLine("          <th>Status</th>");
        sb.AppendLine("          <th>Checksum (xxHash)</th>");
        sb.AppendLine("          <th>Destination Details</th>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("      </thead>");
        sb.AppendLine("      <tbody>");

        foreach (VerificationResultItem item in results)
        {
            string checksumDisplay = item.SourceFile.FullHash.HasValue
                ? FormatChecksumCell(item.SourceFile.FullHash.Value, string.Empty)
                : item.SourceFile.DeepHash.HasValue
                    ? FormatChecksumCell(item.SourceFile.DeepHash.Value, " (Deep)")
                    : item.SourceFile.HeadHash.HasValue
                        ? FormatChecksumCell(item.SourceFile.HeadHash.Value, " (Head)")
                        : "<span class=\"muted\">-</span>";

            StringBuilder destDetails = new();
            foreach (FileMatchStatus status in item.DestinationStatuses.Values)
            {
                destDetails.Append(FormatDestinationLine(summary, status));
            }
            string destText = destDetails.ToString();

            sb.AppendLine("        <tr>");
            sb.AppendLine($"          <td>{WebUtility.HtmlEncode(item.SourceFile.RelativePath)}</td>");
            sb.AppendLine($"          <td>{(item.SourceFile.FileLength / (1024.0 * 1024.0)):F2} MB</td>");
            sb.AppendLine($"          <td>{item.SourceFile.Category}</td>");
            sb.AppendLine($"          <td class=\"status\">{FormatMark(ReportMark.For(item.OverallStatus))}</td>");
            sb.AppendLine($"          <td>{checksumDisplay}</td>");
            sb.AppendLine($"          <td>{destText}</td>");
            sb.AppendLine("        </tr>");
        }

        sb.AppendLine("      </tbody>");
        sb.AppendLine("    </table>");

        if (summary.DuplicateAnalysis is not null && summary.DuplicateAnalysis.Groups.Count > 0)
        {
            sb.AppendLine("    <h2>Destination Duplicate Files &amp; Storage Analysis</h2>");
            sb.AppendLine($"    <p>Potential space saved by removing redundant same-drive copies: <strong>{FormatBytes(summary.DuplicateAnalysis.TotalReclaimableBytes)}</strong>.</p>");
            sb.AppendLine("    <table>");
            sb.AppendLine("      <thead>");
            sb.AppendLine("        <tr>");
            sb.AppendLine("          <th>File Name</th>");
            sb.AppendLine("          <th>Size</th>");
            sb.AppendLine("          <th>Reclaimable Space</th>");
            sb.AppendLine("          <th>Redundancy Type</th>");
            sb.AppendLine("          <th>Locations</th>");
            sb.AppendLine("        </tr>");
            sb.AppendLine("      </thead>");
            sb.AppendLine("      <tbody>");

            foreach (DuplicateGroup group in summary.DuplicateAnalysis.Groups)
            {
                string firstFileName = Path.GetFileName(group.Files[0].File.FullPath);
                string redundancyBadge = group.IsIntraDestination && group.IsCrossDestination
                    ? "<span class=\"badge\">Same-Drive + Multi-Drive</span>"
                    : group.IsIntraDestination
                        ? "<span class=\"badge\">Same-Drive Waste</span>"
                        : "<span class=\"badge\">Multi-Drive Redundant</span>";

                List<string> locs = new();
                foreach (DuplicateFileItem file in group.Files)
                {
                    string primaryTag = file.IsPrimary ? " (Primary)" : " (Duplicate)";
                    locs.Add($"[{WebUtility.HtmlEncode(file.DestinationName)}] {WebUtility.HtmlEncode(file.RelativePath)}{primaryTag}");
                }
                string locsText = string.Join("<br>", locs);

                sb.AppendLine("        <tr>");
                sb.AppendLine($"          <td>{WebUtility.HtmlEncode(firstFileName)}</td>");
                sb.AppendLine($"          <td>{FormatBytes(group.FileSize)}</td>");
                sb.AppendLine($"          <td>{FormatBytes(group.ReclaimableBytes)}</td>");
                sb.AppendLine($"          <td>{redundancyBadge}</td>");
                sb.AppendLine($"          <td style=\"font-size: 0.85rem;\">{locsText}</td>");
                sb.AppendLine("        </tr>");
            }

            sb.AppendLine("      </tbody>");
            sb.AppendLine("    </table>");
        }
        sb.AppendLine("  </div>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");

        await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    private static void AppendVerdict(StringBuilder sb, VerificationSummary summary)
    {
        SafetyVerdict verdict = SafetyVerdict.From(summary);
        string kind = verdict.Kind switch
        {
            SafetyVerdictKind.Safe => " safe",
            SafetyVerdictKind.Partial or SafetyVerdictKind.NotFullyChecked => " partial",
            SafetyVerdictKind.Unsafe => " unsafe",
            _ => string.Empty
        };
        string startTime = summary.TimestampUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        sb.AppendLine($"    <div class=\"verdict{kind}\">");
        sb.AppendLine($"      <h1>{WebUtility.HtmlEncode(verdict.Headline)}</h1>");
        sb.AppendLine($"      <p>{WebUtility.HtmlEncode(verdict.Explanation)}</p>");
        sb.AppendLine(
            $"      <p class=\"supporting\">ParityProof started this check at {startTime} UTC. " +
            "Later changes to the card or the backups are not covered.</p>");
        sb.AppendLine("    </div>");
    }

    private static void AppendBackups(
        StringBuilder sb,
        VerificationSummary summary,
        IReadOnlyList<VerificationResultItem> results)
    {
        BackupDestination[] destinations = ReportFormatting.CollectDestinations(summary, results)
            .Select(destination => new BackupDestination(destination.Id, destination.Label, destination.Label))
            .ToArray();
        if (destinations.Length == 0)
        {
            return;
        }

        ParityMap map = ParityMap.Build(results, destinations, MAX_STRIP_MARKS);
        sb.AppendLine("    <h2>Backup Destinations</h2>");
        foreach (ParityMapRow row in map.Rows)
        {
            AppendBackup(sb, map, row);
        }

        sb.AppendLine("    <div class=\"legend\">");
        foreach (ReportMark mark in new[] { ReportMark.Verified, ReportMark.Missing, ReportMark.Corrupt, ReportMark.NotChecked })
        {
            sb.AppendLine($"      <span class=\"status\">{FormatMark(mark)}</span>");
        }
        sb.AppendLine("    </div>");

        int filesPerMark = map.Rows[0].Cells.Max(cell => cell.FileCount);
        string marks = filesPerMark == 1
            ? "Each mark is one file, in folder and frame order."
            : $"Each mark stands for up to {filesPerMark:N0} files, in folder and frame order. It shows the most serious result among them.";
        string superFast = summary.Mode == VerificationMode.SuperFast
            ? " Super-Fast compares only names and sizes, so a verified file is one with the same name and size."
            : string.Empty;
        sb.AppendLine($"    <p class=\"supporting\">{marks} Only these backups were checked.{superFast}</p>");
    }

    // The strips have only the names, which the user can choose freely.
    private static void AppendBackupFolders(StringBuilder sb, VerificationSummary summary)
    {
        if (summary.Backups is null)
        {
            return;
        }

        sb.AppendLine("    <ul>");
        foreach ((BackupDestination backup, string coverage) in ReportFormatting.DescribeCoverage(summary.Backups))
        {
            sb.AppendLine(
                $"      <li>{WebUtility.HtmlEncode(backup.Name)}: {coverage}, " +
                $"<code>{WebUtility.HtmlEncode(backup.RootPath)}</code></li>");
        }
        sb.AppendLine("    </ul>");
    }

    private static void AppendBackup(StringBuilder sb, ParityMap map, ParityMapRow row)
    {
        string encodedLabel = WebUtility.HtmlEncode(row.Destination.Name);
        string counts = FormatCounts(
            row.Cells.Sum(cell => cell.VerifiedCount),
            row.Cells.Sum(cell => cell.MissingCount),
            row.Cells.Sum(cell => cell.CorruptCount),
            row.Cells.Sum(cell => cell.NotCheckedCount));
        int width = row.Cells.Count * STRIP_MARK_PITCH;
        string scale = string.Create(
            CultureInfo.InvariantCulture,
            $"{(STRIP_MARK_PITCH - 2) / (double)ReportMark.WIDTH} {STRIP_HEIGHT / (double)ReportMark.HEIGHT}");

        sb.AppendLine("    <div class=\"backup\">");
        sb.AppendLine($"      <h3>{encodedLabel}</h3>");
        sb.AppendLine($"      <p>{counts}</p>");
        sb.AppendLine(
            $"      <svg class=\"strip\" role=\"img\" aria-label=\"{encodedLabel}: {counts}\" " +
            $"viewBox=\"0 0 {width} {STRIP_HEIGHT}\" width=\"{width}\">");
        for (int index = 0; index < row.Cells.Count; index++)
        {
            ReportMark mark = ReportMark.For(row.Cells[index].Status);
            string title = WebUtility.HtmlEncode(FormatCellTitle(map, row.Cells[index]));
            sb.AppendLine(
                $"        <path class=\"{mark.CssClass}\" d=\"{mark.Shape}\" " +
                $"transform=\"translate({(index * STRIP_MARK_PITCH) + 1} 0) scale({scale})\"><title>{title}</title></path>");
        }
        sb.AppendLine("      </svg>");
        sb.AppendLine("    </div>");
    }

    private static string FormatCellTitle(ParityMap map, ParityMapCell cell)
    {
        string first = map.Files[cell.FirstFileIndex].SourceFile.RelativePath;
        string last = map.Files[cell.FirstFileIndex + cell.FileCount - 1].SourceFile.RelativePath;
        string files = cell.FileCount == 1 ? first : $"{first} to {last}";
        return $"{files}: {FormatCounts(cell.VerifiedCount, cell.MissingCount, cell.CorruptCount, cell.NotCheckedCount)}";
    }

    private static string FormatCounts(int verified, int missing, int corrupt, int notChecked)
    {
        List<string> counts = new();
        foreach ((int count, string status) in new[]
                 {
                     (verified, "verified"), (missing, "missing"), (corrupt, "corrupt"), (notChecked, "not checked")
                 })
        {
            if (count > 0)
            {
                counts.Add($"{count:N0} {status}");
            }
        }

        return string.Join(", ", counts);
    }

    private static string FormatMark(ReportMark mark) =>
        $"<svg class=\"mark {mark.CssClass}\" viewBox=\"0 0 {ReportMark.WIDTH} {ReportMark.HEIGHT}\" aria-hidden=\"true\">" +
        $"<path d=\"{mark.Shape}\"/></svg>{mark.Label}";

    private static void AppendUnreadableFolders(StringBuilder sb, VerificationSummary summary)
    {
        if (summary.UnreadableFolders.Count == 0)
        {
            return;
        }

        sb.AppendLine("    <h2>Folders That Could Not Be Read</h2>");
        sb.AppendLine("    <p>Files in these folders on the card may be missing from this report.</p>");
        sb.AppendLine("    <ul>");
        foreach (string folder in summary.UnreadableFolders)
        {
            sb.AppendLine($"      <li><code>{WebUtility.HtmlEncode(summary.GetFolderLabel(folder))}</code></li>");
        }
        sb.AppendLine("    </ul>");
    }

    private static void AppendSkippedFileTypes(StringBuilder sb, VerificationSummary summary)
    {
        if (summary.SkippedFileTypes.Count == 0)
        {
            return;
        }

        sb.AppendLine("    <h2>Files That Were Not Checked</h2>");
        sb.AppendLine("    <p>The file filter leaves out these types on the card.</p>");
        sb.AppendLine("    <ul>");
        foreach (SkippedFileType type in summary.SkippedFileTypes)
        {
            sb.AppendLine($"      <li><code>{WebUtility.HtmlEncode(type.GetLabel())}</code>: {type.FileCount:N0}</li>");
        }
        sb.AppendLine("    </ul>");
    }

    // Root paths can contain ": " and ", ", so each destination gets its own line with the path set apart.
    private static string FormatDestinationLine(VerificationSummary summary, FileMatchStatus status)
    {
        string encodedLabel = WebUtility.HtmlEncode(ReportFormatting.GetDestinationLabel(summary, status));
        return $"<div class=\"dest-line\"><code class=\"dest-label\">{encodedLabel}</code>: {status.Status}</div>";
    }

    private static string FormatChecksumCell(ulong hash, string suffix) =>
        $"<code>{ReportFormatting.FormatHash(hash)}</code>{suffix}";

    private static string FormatBytes(long bytes)
    {
        return bytes switch
        {
            >= 1024L * 1024 * 1024 => $"{(bytes / (1024.0 * 1024 * 1024)):F2} GB",
            >= 1024L * 1024 => $"{(bytes / (1024.0 * 1024)):F1} MB",
            >= 1024L => $"{(bytes / 1024.0):F0} KB",
            _ => $"{bytes} B"
        };
    }
}
