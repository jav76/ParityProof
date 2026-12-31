using System;
using System.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class SafetyVerdictTests
{
    [Theory]
    [InlineData(1, VerificationMode.Quick, "The only file has a good copy on every backup.")]
    [InlineData(128, VerificationMode.Full, "All 128 files have a good copy on every backup.")]
    [InlineData(
        1,
        VerificationMode.SuperFast,
        "The only file has a match on every backup by name and size. Super-Fast does not read the files.")]
    [InlineData(
        128,
        VerificationMode.SuperFast,
        "All 128 files have a match on every backup by name and size. Super-Fast does not read the files.")]
    public void SafeCard_SaysWhatWasConfirmed(int files, VerificationMode mode, string explanation)
    {
        SafetyVerdict verdict = SafetyVerdict.From(
            Summary(OverallSafetyStatus.SafeToFormat, verified: files, mode: mode));

        Assert.Equal(SafetyVerdictKind.Safe, verdict.Kind);
        Assert.Equal("This card is safe to format", verdict.Headline);
        Assert.Equal(explanation, verdict.Explanation);
    }

    [Theory]
    [InlineData(1, "Every file is on at least one backup, but 1 file is not on all of them.")]
    [InlineData(124, "Every file is on at least one backup, but 124 files are not on all of them.")]
    public void PartlyBackedUpCard_CountsTheFilesThatNeedAnotherCopy(int partial, string explanation)
    {
        SafetyVerdict verdict = SafetyVerdict.From(
            Summary(OverallSafetyStatus.PartiallyBackedUp, verified: 10, partial: partial));

        Assert.Equal(SafetyVerdictKind.Partial, verdict.Kind);
        Assert.Equal("Some backups are missing files", verdict.Headline);
        Assert.Equal(explanation, verdict.Explanation);
    }

    [Theory]
    [InlineData(1, 0, 0, "1 file is missing from every backup.")]
    [InlineData(52, 0, 0, "52 files are missing from every backup.")]
    [InlineData(0, 1, 0, "1 file has a corrupt or unreadable copy.")]
    [InlineData(0, 2, 0, "2 files have a corrupt or unreadable copy.")]
    [InlineData(2, 1, 0, "2 files are missing from every backup. 1 file has a corrupt or unreadable copy.")]
    [InlineData(1, 0, 1, "1 file is missing from every backup. Another 1 file is on only some of the backups.")]
    [InlineData(0, 1, 3, "1 file has a corrupt or unreadable copy. Another 3 files are on only some of the backups.")]
    [InlineData(
        52,
        1,
        124,
        "52 files are missing from every backup. 1 file has a corrupt or unreadable copy. " +
        "Another 124 files are on only some of the backups.")]
    [InlineData(0, 0, 0, "The verification could not confirm every file.")]
    public void UnsafeCard_NamesEveryProblemAndNoOther(int missing, int corrupt, int partial, string explanation)
    {
        SafetyVerdict verdict = SafetyVerdict.From(Summary(
            OverallSafetyStatus.UnsafeToFormat,
            verified: 10,
            partial: partial,
            missing: missing,
            corrupt: corrupt));

        Assert.Equal(SafetyVerdictKind.Unsafe, verdict.Kind);
        Assert.Equal("Do not format this card", verdict.Headline);
        Assert.Equal(explanation, verdict.Explanation);
    }

    [Fact]
    public void CardWithLeftOutMedia_AsksForAWiderFilter()
    {
        SafetyVerdict verdict = SafetyVerdict.From(Summary(OverallSafetyStatus.NotFullyChecked, verified: 1) with
        {
            SkippedFileTypes = [new(".mp4", 40)]
        });

        Assert.Equal(SafetyVerdictKind.NotFullyChecked, verdict.Kind);
        Assert.Equal("Not every file on this card was checked", verdict.Headline);
        Assert.Equal(
            "The only checked file has a good copy on every backup. " +
            "The file filter left out 40 files that were not checked (.mp4). " +
            "Choose a wider filter and check again before you format the card.",
            verdict.Explanation);
    }

    [Fact]
    public void CardWithAFileOfAnUnknownType_AsksToLookAtItAndNotForAWiderFilter()
    {
        SafetyVerdict verdict = SafetyVerdict.From(Summary(OverallSafetyStatus.NotFullyChecked, verified: 2) with
        {
            SkippedFileTypes = [new(".xyz", 1), new(".ctg", 5)]
        });

        Assert.Equal(SafetyVerdictKind.NotFullyChecked, verdict.Kind);
        Assert.Equal("Not every file on this card was checked", verdict.Headline);
        Assert.Equal(
            "All 2 checked files have a good copy on every backup. " +
            "The file filter left out 6 files that were not checked (.xyz, .ctg). " +
            "ParityProof cannot check 1 file of an unknown type (.xyz). " +
            "Look at it yourself and copy what you need before you format the card.",
            verdict.Explanation);
    }

    [Fact]
    public void CardWithLeftOutMediaAndUnknownTypes_NamesBoth()
    {
        SafetyVerdict verdict = SafetyVerdict.From(Summary(OverallSafetyStatus.NotFullyChecked, verified: 2) with
        {
            SkippedFileTypes = [new(".mp4", 3), new(".dat", 2) { HasLargeFiles = true }, new("", 1)]
        });

        Assert.EndsWith(
            " Choose a wider filter and check again before you format the card. " +
            "ParityProof cannot check 3 files of an unknown type (.dat, no extension). " +
            "Look at them yourself and copy what you need before you format the card.",
            verdict.Explanation);
    }

    [Fact]
    public void CardCheckedWithoutABackupAndWithAnUnknownType_NamesBoth()
    {
        SafetyVerdict verdict = SafetyVerdict.From((Summary(OverallSafetyStatus.NotFullyChecked, verified: 2) with
        {
            SkippedFileTypes = [new(".xyz", 1)]
        }).WithBackups(Coverage(["SSD"], notConnected: ["NAS"])));

        Assert.Equal("Not everything was checked", verdict.Headline);
        Assert.EndsWith(
            " NAS was not connected. Connect it and check again before you format the card. " +
            "ParityProof cannot check 1 file of an unknown type (.xyz). " +
            "Look at it yourself and copy what you need before you format the card.",
            verdict.Explanation);
    }

    [Fact]
    public void CardWithOnlyLeftOutFiles_PointsToTheFilter()
    {
        VerificationSummary summary = Summary(OverallSafetyStatus.NoMediaFound, verified: 0);

        Assert.Equal("No photos or videos found", SafetyVerdict.From(summary).Headline);
        Assert.Equal(
            "No files match the file filter",
            SafetyVerdict.From(summary with { SkippedFileTypes = [new(".mp4", 1)] }).Headline);
    }

    [Fact]
    public void FilesLeftOutByTheFilter_AreNamedInEveryVerdict()
    {
        VerificationSummary safe = Summary(OverallSafetyStatus.SafeToFormat, verified: 2);
        SkippedFileType[] types = [new(".mp4", 7), new(".ctg", 2), new("", 1), new(".dat", 1)];

        Assert.Equal(
            "All 2 checked files have a good copy on every backup. " +
            "The file filter left out 11 files that were not checked (.mp4, .ctg, no extension and more).",
            SafetyVerdict.From(safe with { SkippedFileTypes = types }).Explanation);
        Assert.EndsWith(
            " The file filter left out 1 file that was not checked (.hif).",
            SafetyVerdict.From(safe with { SkippedFileTypes = [new(".hif", 1)] }).Explanation);
        Assert.EndsWith(
            " (.mp4, .ctg, no extension).",
            SafetyVerdict.From(safe with { SkippedFileTypes = types[..3] }).Explanation);
        Assert.All(
            Enum.GetValues<OverallSafetyStatus>(),
            status => Assert.Contains(
                ". The file filter left out 9 files that were not checked (.mp4, .ctg).",
                SafetyVerdict.From(safe with { SafetyStatus = status, SkippedFileTypes = types[..2] }).Explanation));
    }

    [Theory]
    [InlineData(new[] { "." }, "The folder /card")]
    [InlineData(new[] { "DCIM/101" }, "The folder DCIM/101")]
    [InlineData(new[] { "DCIM/101", "DCIM/102" }, "The folder DCIM/101 and 1 other")]
    [InlineData(new[] { "DCIM/101", "DCIM/102", "MISC" }, "The folder DCIM/101 and 2 others")]
    public void CardWithUnreadableFolders_NamesTheFirstOne(string[] folders, string subject)
    {
        VerificationSummary summary = Summary(OverallSafetyStatus.UnsafeToFormat, verified: 10, missing: 1) with
        {
            UnreadableFolders = folders
        };

        Assert.Equal(
            $"{subject} could not be read completely, so some files may not have been checked. " +
            "1 file is missing from every backup.",
            SafetyVerdict.From(summary).Explanation);
    }

    [Fact]
    public void EmptyCard_IsNotCalledSafe()
    {
        SafetyVerdict verdict = SafetyVerdict.From(Summary(OverallSafetyStatus.NoMediaFound));

        Assert.Equal(SafetyVerdictKind.NoMedia, verdict.Kind);
        Assert.Equal("No photos or videos found", verdict.Headline);
        Assert.Contains("do not format this card", verdict.Explanation);
    }

    [Fact]
    public void OnlyASafeSummary_GivesASafeVerdict()
    {
        OverallSafetyStatus[] safeStatuses = Enum.GetValues<OverallSafetyStatus>()
            .Append((OverallSafetyStatus)99)
            .Where(status => SafetyVerdict.From(Summary(status, verified: 3)).Kind == SafetyVerdictKind.Safe)
            .ToArray();

        Assert.Equal(new[] { OverallSafetyStatus.SafeToFormat }, safeStatuses);
        Assert.Equal(SafetyVerdictKind.NotChecked, SafetyVerdict.NotChecked.Kind);
        Assert.Equal(SafetyVerdictKind.InputsChanged, SafetyVerdict.InputsChanged("Source path changed").Kind);
    }

    [Fact]
    public void SafeCard_NamesTheBackupsThatWereChecked()
    {
        VerificationSummary safe = Summary(OverallSafetyStatus.SafeToFormat, verified: 128);

        Assert.Equal(
            "All 128 files have a good copy on every backup. Checked 1 backup: SSD.",
            SafetyVerdict.From(safe.WithBackups(Coverage(["SSD"]))).Explanation);
        Assert.Equal(
            "All 128 files have a good copy on every backup. Checked 5 backups: SSD, NAS, T7 and 2 more.",
            SafetyVerdict.From(safe.WithBackups(Coverage(["SSD", "NAS", "T7", "T5", "T3"]))).Explanation);
    }

    // The user turned it off before the check, maybe long ago, so the card stays safe but the text says it.
    [Fact]
    public void SafeCard_NamesABackupThatWasTurnedOff()
    {
        SafetyVerdict verdict = SafetyVerdict.From(
            Summary(OverallSafetyStatus.SafeToFormat, verified: 128).WithBackups(Coverage(["SSD"], turnedOff: ["NAS"])));

        Assert.Equal(SafetyVerdictKind.Safe, verdict.Kind);
        Assert.Equal(
            "All 128 files have a good copy on every checked backup. Checked 1 of 2 backups: SSD. NAS was turned off.",
            verdict.Explanation);
    }

    [Fact]
    public void CardCheckedWithoutADisconnectedBackup_IsNotSafe()
    {
        VerificationSummary summary = Summary(OverallSafetyStatus.SafeToFormat, verified: 128)
            .WithBackups(Coverage(["SSD"], notConnected: ["NAS"]));

        Assert.Equal(OverallSafetyStatus.NotFullyChecked, summary.SafetyStatus);
        SafetyVerdict verdict = SafetyVerdict.From(summary);
        Assert.Equal(SafetyVerdictKind.NotFullyChecked, verdict.Kind);
        Assert.Equal("Not every backup was checked", verdict.Headline);
        Assert.Equal(
            "All 128 files have a good copy on every checked backup. Checked 1 of 2 backups: SSD. NAS was not connected. " +
            "Connect it and check again before you format the card.",
            verdict.Explanation);
        Assert.Equal(verdict, SafetyVerdict.From(summary with { SafetyStatus = OverallSafetyStatus.SafeToFormat }));
    }

    [Fact]
    public void CardCheckedWithoutABackupAndWithoutItsVideos_NamesBoth()
    {
        SafetyVerdict verdict = SafetyVerdict.From((Summary(OverallSafetyStatus.NotFullyChecked, verified: 1) with
        {
            SkippedFileTypes = [new(".mp4", 40)]
        }).WithBackups(Coverage(["SSD"], notConnected: ["NAS", "T7"])));

        Assert.Equal("Not everything was checked", verdict.Headline);
        Assert.Equal(
            "The only checked file has a good copy on every checked backup. " +
            "The file filter left out 40 files that were not checked (.mp4). " +
            "Checked 1 of 3 backups: SSD. NAS and T7 were not connected. " +
            "Connect every backup, choose a wider filter and check again before you format the card.",
            verdict.Explanation);
    }

    [Theory]
    [InlineData(OverallSafetyStatus.PartiallyBackedUp, SafetyVerdictKind.Partial)]
    [InlineData(OverallSafetyStatus.UnsafeToFormat, SafetyVerdictKind.Unsafe)]
    [InlineData(OverallSafetyStatus.NoMediaFound, SafetyVerdictKind.NoMedia)]
    public void ADisconnectedBackup_IsNamedInEveryVerdictAndHidesNoWorseOne(OverallSafetyStatus status, SafetyVerdictKind expected)
    {
        SafetyVerdict verdict = SafetyVerdict.From(
            Summary(status, verified: 1, partial: 1, missing: 1).WithBackups(Coverage(["SSD"], notConnected: ["NAS"])));

        Assert.Equal(expected, verdict.Kind);
        Assert.EndsWith("NAS was not connected.", verdict.Explanation);
        Assert.DoesNotContain("every backup", verdict.Explanation);
    }

    [Fact]
    public void ChangedInputs_SayWhatChanged()
    {
        SafetyVerdict verdict = SafetyVerdict.InputsChanged("Source path changed");

        Assert.Equal("Check this card again before you format it", verdict.Headline);
        Assert.Equal("Source path changed, so the last result no longer applies.", verdict.Explanation);
    }

    [Fact]
    public void UncheckedCard_AsksForAVerification()
    {
        Assert.Equal("Not checked yet", SafetyVerdict.NotChecked.Headline);
        Assert.Equal(
            "Choose the card and its backups, then check them before you format the card.",
            SafetyVerdict.NotChecked.Explanation);
    }

    private static BackupCoverage Coverage(string[] names, string[]? notConnected = null, string[]? turnedOff = null)
    {
        return new BackupCoverage(Create(names), Create(notConnected ?? []), Create(turnedOff ?? []));

        static BackupDestination[] Create(string[] names) =>
            names.Select(name => new BackupDestination(name, name, $"/media/{name}")).ToArray();
    }

    private static VerificationSummary Summary(
        OverallSafetyStatus status,
        int verified = 0,
        int partial = 0,
        int missing = 0,
        int corrupt = 0,
        VerificationMode mode = VerificationMode.Quick) => new(
        TimestampUtc: new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc),
        SourcePath: "/card",
        Mode: mode,
        TotalFiles: verified + partial + missing + corrupt,
        TotalBytes: 0,
        FullyVerifiedFiles: verified,
        PartiallyVerifiedFiles: partial,
        MissingFiles: missing,
        CorruptFiles: corrupt,
        SafetyStatus: status,
        Duration: TimeSpan.FromSeconds(1));
}
