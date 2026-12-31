using System;
using System.IO;
using ParityProof.Core.Logging;
using ParityProof.Engine.IO;
using Serilog;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Which folders can be the card and its backups. The texts for the user go next to the field of the folder they are about.
/// </summary>
internal static class FolderRules
{
    private static readonly ILogger _logger = AppLogger.ForContext(typeof(FolderRules));

    public static string Canonicalize(string path) =>
        Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static bool TryCanonicalize(string? path, out string canonicalPath)
    {
        canonicalPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            canonicalPath = Canonicalize(path);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to canonicalize path {Path}", path);
            return false;
        }
    }

    public static bool IsSame(string? left, string? right)
    {
        // Case-sensitive on purpose: on a case-sensitive volume a case-only difference is another folder,
        // so an ambiguous match errs toward re-verification.
        return TryCanonicalize(left, out string canonicalLeft) &&
            TryCanonicalize(right, out string canonicalRight) &&
            string.Equals(canonicalLeft, canonicalRight, StringComparison.Ordinal);
    }

    public static bool IsSameOrInside(string? path, string rootPath)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        // Paths that cannot be resolved are treated as affected so the verdict errs toward re-verification.
        if (!TryCanonicalize(path, out string canonicalPath) ||
            !TryCanonicalize(rootPath, out string canonicalRoot))
        {
            return true;
        }

        return string.Equals(canonicalPath, canonicalRoot, StringComparison.OrdinalIgnoreCase) ||
            canonicalPath.StartsWith(canonicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tells if both folders can be used together. Either can be missing.
    /// </summary>
    public static bool CanUseTogether(string? cardPath, string? backupPath, out string problem) =>
        !IsOutOfFlatpakReach(cardPath, out problem) &&
        !IsOutOfFlatpakReach(backupPath, out problem) &&
        AreSeparate(cardPath, backupPath, out problem);

    /// <summary>
    /// Looks only at the paths, so a drive that does not answer cannot block it. A card inside a backup is fine, because
    /// a check does not count its files as a backup.
    /// </summary>
    public static bool AreSeparate(string? cardPath, string? backupPath, out string problem)
    {
        problem = string.Empty;
        if (string.IsNullOrWhiteSpace(cardPath) || string.IsNullOrWhiteSpace(backupPath))
        {
            return true;
        }

        string canonicalCard;
        string canonicalBackup;
        try
        {
            canonicalCard = Canonicalize(cardPath);
            canonicalBackup = Canonicalize(backupPath);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to canonicalize path for validation: card {CardPath}, backup {BackupPath}", cardPath, backupPath);
            problem = DescribeInvalidPath(ex);
            return false;
        }

        if (string.Equals(canonicalCard, canonicalBackup, StringComparison.OrdinalIgnoreCase))
        {
            problem = "This folder is the card itself. Choose a folder on another drive.";
            return false;
        }

        if (canonicalBackup.StartsWith(canonicalCard + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            problem = "This folder is on the card. Choose a folder on another drive.";
            return false;
        }

        return true;
    }

    public static bool IsReachable(string path) => Directory.Exists(path);

    public static string DescribeInvalidPath(Exception error) => $"This is not a valid path: {error.Message}";

    public static bool IsOutOfFlatpakReach(string? path, out string problem)
    {
        const string ALLOW_COMMAND = "flatpak override --user --filesystem=<folder> io.github.jav76.ParityProof";
        string? advice = null;
        if (DocumentPortal.Contains(path))
        {
            advice = $"Allow the folder, then restart ParityProof: {ALLOW_COMMAND} . If every folder is blocked, two " +
                "versions are installed. Remove one: flatpak uninstall io.github.jav76.ParityProof";
        }
        else if (FlatpakSandbox.KeepsToItself(path))
        {
            advice = $"Connect the drive, then restart ParityProof. If that does not help, allow the folder and restart again: " +
                ALLOW_COMMAND;
        }

        problem = advice is null
            ? string.Empty
            : $"Flatpak blocks direct access to '{Path.GetFileName(path!.Trim().TrimEnd('/'))}'. {advice}";
        return advice is not null;
    }
}
