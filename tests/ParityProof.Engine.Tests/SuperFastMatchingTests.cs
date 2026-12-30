using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Cache;
using ParityProof.Engine.Matching;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Super-Fast mode never reads file contents, so a match rests on the name and size alone. Every photo here has the
/// same size, as uncompressed RAW files do, and different contents.
/// </summary>
public sealed class SuperFastMatchingTests : IDisposable
{
    private const int PHOTO_SIZE_BYTES = 4 * 1024;

    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _backupDir;
    private readonly MultiDestinationVerifier _verifier = new();

    public SuperFastMatchingTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_SuperFast_" + Guid.NewGuid().ToString("N"));
        _cardDir = Path.Combine(_rootDir, "card");
        _backupDir = Path.Combine(_rootDir, "backup");
        Directory.CreateDirectory(_cardDir);
        Directory.CreateDirectory(_backupDir);
    }

    [Fact]
    public async Task OnlyFileOfTheSameSizeHasAnotherName_IsMissing()
    {
        WritePhoto(_cardDir, "IMG_0001.JPG");
        WritePhoto(_cardDir, "IMG_0002.JPG");
        WritePhoto(_cardDir, "IMG_0003.JPG");
        WritePhoto(_backupDir, "OLD_7777.JPG");

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync();

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(3, summary.MissingFiles);
        Assert.All(results, item => Assert.Null(StatusOn(item).MatchedFilePath));
        Assert.All(results, item => Assert.Equal(
            "The backup has files of this size, but none with this name. Quick mode can find renamed copies.",
            StatusOn(item).FailureReason));
    }

    // The names and sizes do not say which of the two photos the backup holds, so neither may count as backed up.
    [Fact]
    public async Task OneBackupFileForTwoCardFiles_CountsForNeither()
    {
        WritePhoto(_cardDir, "DCIM", "100CANON", "IMG_0001.JPG");
        WritePhoto(_cardDir, "DCIM", "101CANON", "IMG_0001.JPG");
        WritePhoto(_backupDir, "IMG_0001.JPG");

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync();

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(2, summary.MissingFiles);
        Assert.All(results, item => Assert.Equal(
            "The backup has fewer files with this name and size than the card. Quick mode can tell which are missing.",
            StatusOn(item).FailureReason));
    }

    [Fact]
    public async Task SameNameWithAnotherExtension_IsMissing()
    {
        WritePhoto(_cardDir, "IMG_0001.JPG");
        WritePhoto(_backupDir, "IMG_0001.CR3");

        (VerificationSummary summary, _) = await VerifyAsync();

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
    }

    [Theory]
    [InlineData("100CANON", "101CANON")]
    [InlineData("101CANON", "100CANON")]
    public async Task BackupInTheSameFolder_CountsForTheCardFileInThatFolder(string backedUpFolder, string otherFolder)
    {
        WritePhoto(_cardDir, "DCIM", "100CANON", "IMG_0001.JPG");
        WritePhoto(_cardDir, "DCIM", "101CANON", "IMG_0001.JPG");
        WritePhoto(_backupDir, "DCIM", backedUpFolder, "IMG_0001.JPG");

        (_, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync();

        Assert.Equal(MediaStatus.Verified, StatusOn(ItemIn(results, backedUpFolder)).Status);
        Assert.Equal(MediaStatus.Missing, StatusOn(ItemIn(results, otherFolder)).Status);
    }

    [Theory]
    [InlineData("100CANON", "101CANON")]
    [InlineData("101CANON", "100CANON")]
    public async Task SecondCopyInAnotherFolder_CountsForTheOtherCardFile(string samePathFolder, string otherFolder)
    {
        WritePhoto(_cardDir, "DCIM", "100CANON", "IMG_0001.JPG");
        WritePhoto(_cardDir, "DCIM", "101CANON", "IMG_0001.JPG");
        string movedCopy = WritePhoto(_backupDir, "Sorted", "IMG_0001.JPG");
        string samePath = WritePhoto(_backupDir, "dcim", samePathFolder.ToLowerInvariant(), "IMG_0001.JPG");

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync();

        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.Equal(samePath, StatusOn(ItemIn(results, samePathFolder)).MatchedFilePath);
        Assert.Equal(movedCopy, StatusOn(ItemIn(results, otherFolder)).MatchedFilePath);
    }

    // The cache remembers the path relative to the folder that was checked then, which can be a parent of this one.
    [Fact]
    public async Task EarlierCheckOfTheParentFolder_DoesNotChangeWhichFolderMatches()
    {
        WritePhoto(_cardDir, "100CANON", "IMG_0001.JPG");
        WritePhoto(_cardDir, "101CANON", "IMG_0001.JPG");
        string shoot = Path.Combine(_backupDir, "Shoot");
        WritePhoto(shoot, "101CANON", "IMG_0001.JPG");
        SqliteIndexCache cache = new(Path.Combine(_rootDir, "cache_index.db"));
        MultiDestinationVerifier verifier = new(cache);
        await verifier.VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", _backupDir)],
            VerificationMode.Quick,
            FilterPreset.PhotosOnly);

        (_, IReadOnlyList<VerificationResultItem> results) = await verifier.VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", shoot)],
            VerificationMode.SuperFast,
            FilterPreset.PhotosOnly);

        Assert.Equal(MediaStatus.Verified, StatusOn(ItemIn(results, "101CANON")).Status);
        Assert.Equal(MediaStatus.Missing, StatusOn(ItemIn(results, "100CANON")).Status);
    }

    // The cache looks paths up without regard to case, so one of these two backup files would count twice.
    [LinuxFact]
    public async Task BackupPathsThatDifferOnlyInCase_AreCountedAsTheyAreOnDisk()
    {
        WritePhoto(_cardDir, "100CANON", "IMG_0001.JPG");
        WritePhoto(_cardDir, "101CANON", "IMG_0001.JPG");
        WritePhoto(_backupDir, "trip", "IMG_0001.JPG");
        string smallerFile = WritePhoto(_backupDir, "Trip", "IMG_0001.JPG");
        File.WriteAllBytes(smallerFile, new byte[PHOTO_SIZE_BYTES / 2]);
        MultiDestinationVerifier verifier = new(new SqliteIndexCache(Path.Combine(_rootDir, "cache_index.db")));
        List<BackupDestination> destinations = [new BackupDestination("ssd", "SSD", _backupDir)];
        await verifier.VerifyAsync(_cardDir, destinations, VerificationMode.Quick, FilterPreset.PhotosOnly);

        for (int i = 0; i < 10; i++)
        {
            (VerificationSummary summary, _) = await verifier.VerifyAsync(
                _cardDir,
                destinations,
                VerificationMode.SuperFast,
                FilterPreset.PhotosOnly);

            Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        }
    }

    [Fact]
    public async Task MatchingASingleFile_IsRefused()
    {
        MediaFile file = new("IMG_0001.JPG", "/card/IMG_0001.JPG", 1, DateTime.UtcNow, MediaCategory.PhotoStandard);

        await Assert.ThrowsAsync<ArgumentException>(() => new ContentAddressedMatcher().MatchFileAsync(
            file,
            new BackupDestination("ssd", "SSD", _backupDir),
            new Dictionary<long, List<MediaFile>>(),
            VerificationMode.SuperFast));
    }

    [Fact]
    public async Task ReorganizedBackupWithOriginalNames_IsVerified()
    {
        WritePhoto(_cardDir, "DCIM", "100CANON", "IMG_0001.JPG");
        WritePhoto(_cardDir, "DCIM", "100CANON", "IMG_0002.JPG");
        WritePhoto(_backupDir, "2026", "12", "img_0001.jpg");
        WritePhoto(_backupDir, "2026", "12", "IMG_0002.JPG");

        (VerificationSummary summary, _) = await VerifyAsync();

        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.Equal(2, summary.FullyVerifiedFiles);
    }

    [Fact]
    public async Task SameNameWithAnotherSize_IsMissing()
    {
        WritePhoto(_cardDir, "IMG_0001.JPG");
        File.WriteAllBytes(Path.Combine(_backupDir, "IMG_0001.JPG"), new byte[PHOTO_SIZE_BYTES - 1]);

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync();

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(
            "No file found with matching byte size.",
            StatusOn(Assert.Single(results)).FailureReason);
    }

    [Fact]
    public async Task EachBackup_IsMatchedOnItsOwn()
    {
        string secondBackup = Path.Combine(_rootDir, "nas");
        WritePhoto(_cardDir, "IMG_0001.JPG");
        WritePhoto(_cardDir, "IMG_0002.JPG");
        WritePhoto(_backupDir, "IMG_0001.JPG");
        WritePhoto(_backupDir, "IMG_0002.JPG");
        WritePhoto(secondBackup, "IMG_0001.JPG");

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
            await VerifyAsync(new BackupDestination("nas", "NAS", secondBackup));

        Assert.Equal(OverallSafetyStatus.PartiallyBackedUp, summary.SafetyStatus);
        VerificationResultItem second = results.Single(item => item.SourceFile.RelativePath == "IMG_0002.JPG");
        Assert.Equal(MediaStatus.Verified, StatusOn(second).Status);
        Assert.Equal(MediaStatus.Missing, second.DestinationStatuses["nas"].Status);
        Assert.Equal("nas", second.DestinationStatuses["nas"].DestinationId);
        Assert.Equal(secondBackup, second.DestinationStatuses["nas"].DestinationRootPath);
        Assert.Equal(1, summary.FullyVerifiedFiles);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_rootDir, recursive: true);
    }

    private static string WritePhoto(string root, params string[] relativePath)
    {
        string path = Path.Combine([root, .. relativePath]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] content = new byte[PHOTO_SIZE_BYTES];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static FileMatchStatus StatusOn(VerificationResultItem item) => item.DestinationStatuses["ssd"];

    private static VerificationResultItem ItemIn(IReadOnlyList<VerificationResultItem> results, string folder) =>
        results.Single(item => item.SourceFile.RelativePath.Contains(folder, StringComparison.Ordinal));

    private Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
        params BackupDestination[] otherBackups)
    {
        List<BackupDestination> destinations = [new BackupDestination("ssd", "SSD", _backupDir), .. otherBackups];
        return _verifier.VerifyAsync(_cardDir, destinations, VerificationMode.SuperFast, FilterPreset.PhotosOnly);
    }
}
