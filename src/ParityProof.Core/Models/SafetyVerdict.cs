using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;

namespace ParityProof.Core.Models;

/// <summary>
/// Answers one question: can this card be formatted? It is always worked out from a verification summary, or from the
/// lack of a current one. Only a summary that says <see cref="OverallSafetyStatus.SafeToFormat"/> gives a safe verdict.
/// </summary>
public sealed record SafetyVerdict
{
    private const int MAX_NAMED_FILE_TYPES = 3;
    private const int MAX_NAMED_BACKUPS = 3;

    private SafetyVerdict(SafetyVerdictKind kind, string headline, string explanation)
    {
        Kind = kind;
        Headline = headline;
        Explanation = explanation;
    }

    public static SafetyVerdict NotChecked { get; } = new(
        SafetyVerdictKind.NotChecked,
        "Not checked yet",
        "Choose the card and its backups, then check them before you format the card.");

    public SafetyVerdictKind Kind { get; }

    public string Headline { get; }

    public string Explanation { get; }

    /// <param name="reason">What changed, as a clause without a final period: "Source path changed".</param>
    public static SafetyVerdict InputsChanged(string reason) => new(
        SafetyVerdictKind.InputsChanged,
        "Check this card again before you format it",
        $"{reason}, so the last result no longer applies.");

    public static SafetyVerdict From(VerificationSummary summary) => summary.SafetyStatus switch
    {
        OverallSafetyStatus.SafeToFormat when !HasDisconnectedBackup(summary) => new SafetyVerdict(
            SafetyVerdictKind.Safe,
            "This card is safe to format",
            ExplainSafe(summary) + ExplainSkippedFiles(summary) + ExplainBackups(summary)),
        OverallSafetyStatus.SafeToFormat or OverallSafetyStatus.NotFullyChecked => ExplainNotFullyChecked(summary),
        OverallSafetyStatus.PartiallyBackedUp => new SafetyVerdict(
            SafetyVerdictKind.Partial,
            "Some backups are missing files",
            $"Every file is on at least one backup, but {FormatFiles(summary.PartiallyVerifiedFiles, "is", "are")} " +
            "not on all of them." + ExplainSkippedFiles(summary) + ExplainBackups(summary)),
        OverallSafetyStatus.NoMediaFound => new SafetyVerdict(
            SafetyVerdictKind.NoMedia,
            summary.SkippedFileTypes.Count == 0 ? "No photos or videos found" : "No files match the file filter",
            "Nothing was checked, so do not format this card. Check the folder and the file filter." +
            ExplainSkippedFiles(summary) + ExplainUncheckedBackups(summary)),
        _ => new SafetyVerdict(
            SafetyVerdictKind.Unsafe,
            "Do not format this card",
            ExplainUnsafe(summary) + ExplainSkippedFiles(summary) + ExplainBackups(summary))
    };

    private static bool HasDisconnectedBackup(VerificationSummary summary) =>
        summary.Backups is { NotConnected.Count: > 0 };

    private static SafetyVerdict ExplainNotFullyChecked(VerificationSummary summary)
    {
        bool hasDisconnectedBackup = HasDisconnectedBackup(summary);
        bool hasUnknownFiles = summary.SkippedFileTypes.Any(type => type.IsUnknown());
        string headline = (hasDisconnectedBackup, summary.SkippedFileTypes.Any(type => type.MayHoldMedia())) switch
        {
            (true, true) => "Not everything was checked",
            (true, false) => "Not every backup was checked",
            _ => "Not every file on this card was checked"
        };
        string? advice = (hasDisconnectedBackup, summary.SkippedFileTypes.Any(type => type.IsMedia())) switch
        {
            (true, true) => "Connect every backup, choose a wider filter",
            (true, false) => summary.Backups!.NotConnected.Count == 1 ? "Connect it" : "Connect them",
            (false, false) when hasUnknownFiles => null,
            _ => "Choose a wider filter"
        };
        return new SafetyVerdict(
            SafetyVerdictKind.NotFullyChecked,
            headline,
            $"{ExplainSafe(summary)}{ExplainSkippedFiles(summary)}{ExplainBackups(summary)}" +
            (advice is null ? string.Empty : $" {advice} and check again before you format the card.") +
            (hasUnknownFiles ? ExplainUnknownFiles(summary) : string.Empty));
    }

    // A wider filter does not help here, because no filter includes a type that ParityProof does not know.
    private static string ExplainUnknownFiles(VerificationSummary summary)
    {
        SkippedFileType[] types = summary.SkippedFileTypes.Where(type => type.IsUnknown()).ToArray();
        int files = types.Sum(type => type.FileCount);
        return $" ParityProof cannot check {(files == 1 ? "1 file" : $"{files:N0} files")} of an unknown type " +
            $"({FormatTypes(types)}). Look at {(files == 1 ? "it" : "them")} yourself and copy what you need before you " +
            "format the card.";
    }

    private static string FormatEveryBackup(VerificationSummary summary) =>
        summary.Backups is { NotConnected.Count: > 0 } or { TurnedOff.Count: > 0 } ? "every checked backup" : "every backup";

    // Without this, a card that was checked with fewer backups than usual would look like any other.
    private static string ExplainBackups(VerificationSummary summary)
    {
        if (summary.Backups is not { Checked.Count: > 0 } backups)
        {
            return ExplainUncheckedBackups(summary);
        }

        int total = backups.Checked.Count + backups.NotConnected.Count + backups.TurnedOff.Count;
        string count = backups.Checked.Count == total ? $"{total}" : $"{backups.Checked.Count} of {total}";
        return $" Checked {count} {(total == 1 ? "backup" : "backups")}: {FormatNames(backups.Checked)}." +
            ExplainUncheckedBackups(summary);
    }

    private static string ExplainUncheckedBackups(VerificationSummary summary) => summary.Backups is null
        ? string.Empty
        : ExplainUnchecked(summary.Backups.NotConnected, "not connected") +
            ExplainUnchecked(summary.Backups.TurnedOff, "turned off");

    private static string ExplainUnchecked(IReadOnlyList<BackupDestination> backups, string reason) => backups.Count switch
    {
        0 => string.Empty,
        1 => $" {backups[0].Name} was {reason}.",
        _ => $" {FormatNames(backups)} were {reason}."
    };

    private static string FormatNames(IReadOnlyList<BackupDestination> backups)
    {
        List<string> names = backups.Take(MAX_NAMED_BACKUPS).Select(backup => backup.Name).ToList();
        if (backups.Count > MAX_NAMED_BACKUPS)
        {
            names.Add($"{backups.Count - MAX_NAMED_BACKUPS} more");
        }

        return names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
    }

    private static string ExplainSafe(VerificationSummary summary)
    {
        string kind = summary.SkippedFileTypes.Count == 0 ? string.Empty : "checked ";
        string files = summary.TotalFiles == 1 ? $"The only {kind}file" : $"All {summary.TotalFiles:N0} {kind}files";
        string verb = summary.TotalFiles == 1 ? "has" : "have";
        return summary.Mode == VerificationMode.SuperFast
            ? $"{files} {verb} a match on {FormatEveryBackup(summary)} by name and size. Super-Fast does not read the files."
            : $"{files} {verb} a good copy on {FormatEveryBackup(summary)}.";
    }

    private static string ExplainUnsafe(VerificationSummary summary)
    {
        List<string> sentences = new();
        if (summary.UnreadableFolders.Count > 0)
        {
            sentences.Add(
                $"{FormatFolders(summary)} could not be read completely, so some files may not have been checked.");
        }

        if (summary.MissingFiles > 0)
        {
            sentences.Add($"{FormatFiles(summary.MissingFiles, "is", "are")} missing from {FormatEveryBackup(summary)}.");
        }

        // One backup can hold a good copy of a file while another holds a bad one, so this must not say that the
        // file has no good copy at all.
        if (summary.CorruptFiles > 0)
        {
            sentences.Add($"{FormatFiles(summary.CorruptFiles, "has", "have")} a corrupt or unreadable copy.");
        }

        if (sentences.Count == 0)
        {
            sentences.Add("The verification could not confirm every file.");
        }

        if (summary.PartiallyVerifiedFiles > 0)
        {
            sentences.Add(
                $"Another {FormatFiles(summary.PartiallyVerifiedFiles, "is", "are")} on only some of the backups.");
        }

        return string.Join(" ", sentences);
    }

    private static string ExplainSkippedFiles(VerificationSummary summary)
    {
        if (summary.SkippedFileTypes.Count == 0)
        {
            return string.Empty;
        }

        int files = summary.SkippedFileTypes.Sum(type => type.FileCount);
        string noun = files == 1 ? "file" : "files";
        string verb = files == 1 ? "was" : "were";
        return $" The file filter left out {files:N0} {noun} that {verb} not checked ({FormatTypes(summary.SkippedFileTypes)}).";
    }

    private static string FormatTypes(IReadOnlyList<SkippedFileType> types)
    {
        string names = string.Join(", ", types.Take(MAX_NAMED_FILE_TYPES).Select(type => type.GetLabel()));
        return types.Count > MAX_NAMED_FILE_TYPES ? $"{names} and more" : names;
    }

    private static string FormatFolders(VerificationSummary summary)
    {
        string firstFolder = summary.GetFolderLabel(summary.UnreadableFolders[0]);
        return summary.UnreadableFolders.Count switch
        {
            1 => $"The folder {firstFolder}",
            2 => $"The folder {firstFolder} and 1 other",
            int count => $"The folder {firstFolder} and {count - 1} others"
        };
    }

    private static string FormatFiles(int count, string singularVerb, string pluralVerb) =>
        count == 1 ? $"1 file {singularVerb}" : $"{count:N0} files {pluralVerb}";
}
