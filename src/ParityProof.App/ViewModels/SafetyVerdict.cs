using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Answers one question: can this card be formatted? It is always worked out from a verification summary, or from the
/// lack of a current one. Only a summary that says <see cref="OverallSafetyStatus.SafeToFormat"/> gives a safe verdict.
/// </summary>
public sealed record SafetyVerdict
{
    private const int MAX_NAMED_FILE_TYPES = 3;

    private SafetyVerdict(SafetyVerdictKind kind, string headline, string explanation)
    {
        Kind = kind;
        Headline = headline;
        Explanation = explanation;
    }

    public static SafetyVerdict NotChecked { get; } = new(
        SafetyVerdictKind.NotChecked,
        "Not checked yet",
        "Choose the card and its backups, then run a verification before you format the card.");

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
        OverallSafetyStatus.SafeToFormat => new SafetyVerdict(
            SafetyVerdictKind.Safe,
            "This card is safe to format",
            ExplainSafe(summary) + ExplainSkippedFiles(summary)),
        OverallSafetyStatus.NotFullyChecked => new SafetyVerdict(
            SafetyVerdictKind.NotFullyChecked,
            "Not every file on this card was checked",
            $"{ExplainSafe(summary)}{ExplainSkippedFiles(summary)} " +
            "Choose a wider filter and verify again before you format the card."),
        OverallSafetyStatus.PartiallyBackedUp => new SafetyVerdict(
            SafetyVerdictKind.Partial,
            "Some backups are missing files",
            $"Every file is on at least one backup, but {FormatFiles(summary.PartiallyVerifiedFiles, "is", "are")} " +
            "not on all of them." + ExplainSkippedFiles(summary)),
        OverallSafetyStatus.NoMediaFound => new SafetyVerdict(
            SafetyVerdictKind.NoMedia,
            summary.SkippedFileTypes.Count == 0 ? "No photos or videos found" : "No files match the file filter",
            "Nothing was checked, so do not format this card. Check the folder and the file filter." +
            ExplainSkippedFiles(summary)),
        _ => new SafetyVerdict(
            SafetyVerdictKind.Unsafe,
            "Do not format this card",
            ExplainUnsafe(summary) + ExplainSkippedFiles(summary))
    };

    private static string ExplainSafe(VerificationSummary summary)
    {
        string kind = summary.SkippedFileTypes.Count == 0 ? string.Empty : "checked ";
        string files = summary.TotalFiles == 1 ? $"The only {kind}file" : $"All {summary.TotalFiles} {kind}files";
        string verb = summary.TotalFiles == 1 ? "has" : "have";
        return summary.Mode == VerificationMode.SuperFast
            ? $"{files} {verb} a match on every backup by name and size. Super-Fast does not read the files."
            : $"{files} {verb} a good copy on every backup.";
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
            sentences.Add($"{FormatFiles(summary.MissingFiles, "is", "are")} missing from every backup.");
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
        string types = string.Join(", ", summary.SkippedFileTypes.Take(MAX_NAMED_FILE_TYPES).Select(type => type.GetLabel()));
        string more = summary.SkippedFileTypes.Count > MAX_NAMED_FILE_TYPES ? " and more" : string.Empty;
        return $" The file filter left out {files} {noun} that {verb} not checked ({types}{more}).";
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
        count == 1 ? $"1 file {singularVerb}" : $"{count} files {pluralVerb}";
}
