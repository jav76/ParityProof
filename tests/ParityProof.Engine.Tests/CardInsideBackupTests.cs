using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Transfer;

namespace ParityProof.Engine.Tests;

/// <summary>
/// A card folder may lie inside the backup folder, for example an import folder inside the photo library. Its own
/// files are then no backup: each photo needs another copy elsewhere in the backup folder.
/// </summary>
public sealed class CardInsideBackupTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _libraryDir;
    private readonly string _cardDir;

    public CardInsideBackupTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_CardInside_" + Guid.NewGuid().ToString("N"));
        _libraryDir = Path.Combine(_rootDir, "library");
        _cardDir = Directory.CreateDirectory(Path.Combine(_libraryDir, "import", "card")).FullName;
    }

    [Theory]
    [InlineData(VerificationMode.SuperFast)]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task PhotoThatIsOnlyOnTheCard_IsMissing(VerificationMode mode)
    {
        WritePhoto(_cardDir, "DCIM", "IMG_0001.JPG");

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, await VerifyAsync(_cardDir, _libraryDir, mode));
    }

    // The folders next to the card must still count, also one whose name starts with the name of the card folder.
    [Theory]
    [InlineData(VerificationMode.SuperFast)]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task PhotoWithACopyElsewhereInTheBackup_IsVerifiedWithThatCopy(VerificationMode mode)
    {
        string photo = WritePhoto(_cardDir, "DCIM", "IMG_0001.JPG");
        string copy = CopyTo(photo, _libraryDir, "import", "card 2", "IMG_0001.JPG");

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
            await RunVerifierAsync(_cardDir, _libraryDir, mode);

        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.Equal(copy, Assert.Single(results).DestinationStatuses["library"].MatchedFilePath);
    }

    [SymlinkTheory]
    [InlineData("card", "library")]
    [InlineData("card", "library-link")]
    [InlineData("card-link", "library")]
    [InlineData("import-link/card", "library")]
    [InlineData("relative-link", "library-link")]
    [InlineData("card", "card-link")]
    [InlineData("card", "import-link/card/DCIM")]
    public async Task CardReachedThroughALink_IsNotItsOwnBackup(string source, string backup)
    {
        WritePhoto(_cardDir, "DCIM", "IMG_0001.JPG");
        Directory.CreateSymbolicLink(Path.Combine(_rootDir, "library-link"), _libraryDir);
        Directory.CreateSymbolicLink(Path.Combine(_rootDir, "import-link"), Path.Combine(_libraryDir, "import"));
        Directory.CreateSymbolicLink(Path.Combine(_rootDir, "card-link"), Path.Combine(_rootDir, "import-link", "card"));
        Directory.CreateSymbolicLink(Path.Combine(_rootDir, "relative-link"), Path.Combine("library", "import", "card"));

        Assert.Equal(
            OverallSafetyStatus.UnsafeToFormat,
            await VerifyAsync(PathOf(source), PathOf(backup), VerificationMode.Quick));
    }

    [LinuxFact]
    public async Task FolderThatDiffersFromTheCardOnlyInCase_StillCounts()
    {
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        CopyTo(photo, _libraryDir, "import", "CARD", "IMG_0001.JPG");

        Assert.Equal(OverallSafetyStatus.SafeToFormat, await VerifyAsync(_cardDir, _libraryDir, VerificationMode.Quick));
    }

    [CaseInsensitiveTempFact]
    public async Task CardPathTypedInAnotherCase_IsNotItsOwnBackup()
    {
        WritePhoto(_cardDir, "IMG_0001.JPG");

        Assert.Equal(
            OverallSafetyStatus.UnsafeToFormat,
            await VerifyAsync(Path.Combine(_libraryDir, "IMPORT", "Card"), _libraryDir, VerificationMode.Quick));
    }

    [Fact]
    public async Task PhotoOnTheCardAndItsOnlyBackup_AreNotDuplicates()
    {
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        CopyTo(photo, _libraryDir, "2026", "IMG_0001.JPG");
        List<BackupDestination> destinations = [new("library", "Library", _libraryDir)];

        DuplicateScanResult scan = await new DuplicateScan(new DuplicateAnalyzer()).RunAsync(
            _cardDir,
            destinations,
            VerificationMode.Quick,
            FilterPreset.PhotosOnly);
        (VerificationSummary summary, _) = await new MultiDestinationVerifier().VerifyAsync(
            _cardDir,
            destinations,
            VerificationMode.Quick,
            FilterPreset.PhotosOnly,
            scanDuplicates: true);

        Assert.Empty(scan.Analysis.Groups);
        Assert.Empty(summary.DuplicateAnalysis!.Groups);
    }

    // Copying to "library/DCIM" would write into the card here, because the card is that folder.
    [Fact]
    public async Task CopyThatWouldLandOnTheCard_IsRefused()
    {
        string card = Path.Combine(_libraryDir, "DCIM");
        WritePhoto(card, "DCIM", "IMG_0001.JPG");
        string otherPhoto = WritePhoto(card, "MISC", "IMG_0002.JPG");
        (_, IReadOnlyList<VerificationResultItem> results) =
            await RunVerifierAsync(card, _libraryDir, VerificationMode.Quick);

        CopyBatchResult copy = await new MediaCopier().CopyMissingFilesAsync(
            results.Select(item => item.SourceFile).ToList(),
            _libraryDir);

        CopyFailure failure = Assert.Single(copy.Failures);
        Assert.Equal("DCIM/IMG_0001.JPG", failure.RelativePath);
        Assert.Contains("on the card itself", failure.ErrorMessage);
        Assert.Equal(1, copy.CopiedCount);
        Assert.False(File.Exists(Path.Combine(card, "IMG_0001.JPG")));
        Assert.Equal(File.ReadAllBytes(otherPhoto), File.ReadAllBytes(Path.Combine(_libraryDir, "MISC", "IMG_0002.JPG")));
    }

    // The part before ".." is a link here, so ".." leads up from the place that link points to.
    [SymlinkFact]
    public async Task LinkThatGoesUpFromAnotherLink_LeadsToTheCard()
    {
        WritePhoto(_cardDir, "IMG_0001.JPG");
        string deepFolder = Directory.CreateDirectory(Path.Combine(_libraryDir, "deep")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(_rootDir, "hop"), deepFolder);
        string link = Path.Combine(_rootDir, "card-link");
        Directory.CreateSymbolicLink(link, Path.Combine("hop", "..", "import", "card"));

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, await VerifyAsync(link, _libraryDir, VerificationMode.Quick));
    }

    [LinuxFact]
    public async Task BackupLinkThatOnlyLooksLikeItLeadsIntoTheCard_StillCounts()
    {
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        Directory.CreateDirectory(Path.Combine(_rootDir, "real", "a"));
        CopyTo(photo, Path.Combine(_rootDir, "real"), "backup", "IMG_0001.JPG");
        Directory.CreateSymbolicLink(Path.Combine(_cardDir, "hop"), Path.Combine(_rootDir, "real", "a"));
        string backup = Path.Combine(_rootDir, "backup-link");
        Directory.CreateSymbolicLink(backup, Path.Combine(_cardDir, "hop", "..", "backup"));

        Assert.Equal(OverallSafetyStatus.SafeToFormat, await VerifyAsync(_cardDir, backup, VerificationMode.Quick));
    }

    public void Dispose() => Directory.Delete(_rootDir, recursive: true);

    private string PathOf(string name) => name switch
    {
        "card" => _cardDir,
        "library" => _libraryDir,
        _ => Path.Combine([_rootDir, .. name.Split('/')]),
    };

    private static async Task<OverallSafetyStatus> VerifyAsync(string source, string backup, VerificationMode mode) =>
        (await RunVerifierAsync(source, backup, mode)).Summary.SafetyStatus;

    private static Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> RunVerifierAsync(
        string source,
        string backup,
        VerificationMode mode) =>
        new MultiDestinationVerifier().VerifyAsync(
            source,
            [new BackupDestination("library", "Library", backup)],
            mode,
            FilterPreset.PhotosOnly);

    private static string WritePhoto(string root, params string[] relativeParts)
    {
        string path = Path.Combine([root, .. relativeParts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] content = new byte[4096];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static string CopyTo(string file, string root, params string[] relativeParts)
    {
        string path = Path.Combine([root, .. relativeParts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(file, path);
        return path;
    }
}
