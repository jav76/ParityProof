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

namespace ParityProof.Engine.Tests;

/// <summary>
/// On a case-sensitive drive, IMG_1.JPG and img_1.jpg are two files. Neither may be taken for the other.
/// </summary>
public sealed class CaseOnlyFileNameTests : IDisposable
{
    private const int PHOTO_SIZE_BYTES = 4096;
    private const int PAIR_COUNT = 10;

    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _backupDir;

    public CaseOnlyFileNameTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_CaseOnly_" + Guid.NewGuid().ToString("N"));
        _cardDir = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        _backupDir = Directory.CreateDirectory(Path.Combine(_rootDir, "backup")).FullName;
    }

    [LinuxTheory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task CardFileWithoutABackup_IsReportedNextToOneThatHasIt(VerificationMode mode)
    {
        for (int i = 0; i < PAIR_COUNT; i++)
        {
            string backedUp = WritePhoto(_cardDir, $"IMG_{i:D4}.JPG");
            WritePhoto(_cardDir, $"img_{i:D4}.jpg");
            File.Copy(backedUp, Path.Combine(_backupDir, $"IMG_{i:D4}.JPG"));
        }

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync(mode);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(
            Enumerable.Range(0, PAIR_COUNT).Select(i => $"IMG_{i:D4}.JPG"),
            results.Where(item => item.IsFullyVerified)
                .Select(item => item.SourceFile.RelativePath)
                .Order(StringComparer.Ordinal));
    }

    [LinuxTheory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task BackupFoldersThatDifferOnlyInCase_AreEachMatchedToTheirOwnFile(VerificationMode mode)
    {
        string firstBackup = Path.Combine(_backupDir, "Trip", "IMG_0001.JPG");
        string secondBackup = Path.Combine(_backupDir, "trip", "IMG_0001.JPG");
        Directory.CreateDirectory(Path.GetDirectoryName(firstBackup)!);
        Directory.CreateDirectory(Path.GetDirectoryName(secondBackup)!);
        File.Copy(WritePhoto(_cardDir, "100CANON", "IMG_0001.JPG"), firstBackup);
        File.Copy(WritePhoto(_cardDir, "101CANON", "IMG_0001.JPG"), secondBackup);

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync(mode);

        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.Equal(
            [firstBackup, secondBackup],
            results.OrderBy(item => item.SourceFile.RelativePath)
                .Select(item => item.DestinationStatuses["ssd"].MatchedFilePath));
    }

    [LinuxTheory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task DamagedBackup_IsNotReportedAsTheGoodFileNextToIt(VerificationMode mode)
    {
        for (int i = 0; i < PAIR_COUNT; i++)
        {
            // Half of the pairs have the damaged file in upper case, so the order the files are found in is irrelevant.
            string damagedName = i % 2 == 0 ? $"IMG_{i:D4}.JPG" : $"img_{i:D4}.jpg";
            string goodName = i % 2 == 0 ? $"img_{i:D4}.jpg" : $"IMG_{i:D4}.JPG";
            WritePhoto(_cardDir, damagedName);
            WritePhoto(_backupDir, damagedName);
            File.Copy(WritePhoto(_cardDir, goodName), Path.Combine(_backupDir, goodName));
        }

        (_, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync(mode);

        Assert.Equal(PAIR_COUNT, results.Count(item => item.DestinationStatuses["ssd"].Status == MediaStatus.Corrupt));
        Assert.All(results, item => Assert.Equal(
            Path.Combine(_backupDir, item.SourceFile.RelativePath),
            item.DestinationStatuses["ssd"].MatchedFilePath));
    }

    [LinuxTheory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task DamagedBackupInAFolderWithOtherCase_IsStillFound(VerificationMode mode)
    {
        WritePhoto(_cardDir, "DCIM", "IMG_0001.JPG");
        string damaged = WritePhoto(_backupDir, "dcim", "IMG_0001.JPG");

        (_, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync(mode);

        FileMatchStatus status = Assert.Single(results).DestinationStatuses["ssd"];
        Assert.Equal(MediaStatus.Corrupt, status.Status);
        Assert.Equal(damaged, status.MatchedFilePath);
    }

    [Theory]
    [InlineData("Trip", "trip")]
    [InlineData("trip", "Trip")]
    public void SuperFast_ReportsThePhotoThatIsMissing(string firstFolder, string secondFolder)
    {
        MediaFile first = DescribeUnread(_cardDir, firstFolder);
        MediaFile second = DescribeUnread(_cardDir, secondFolder);

        IReadOnlyList<FileMatchStatus> statuses = ContentAddressedMatcher.MatchByNameAndSize(
            [first, second],
            new BackupDestination("ssd", "SSD", _backupDir),
            [DescribeUnread(_backupDir, secondFolder)]);

        Assert.Equal([MediaStatus.Missing, MediaStatus.Verified], statuses.Select(status => status.Status));
    }

    [LinuxTheory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task MatchingOneFileWithoutACache_DoesNotCompareItWithItself(VerificationMode mode)
    {
        MediaFile photo = DescribePhoto(WritePhoto(_rootDir, "A", "IMG_0001.JPG"));
        MediaFile otherPhoto = DescribePhoto(WritePhoto(_rootDir, "a", "IMG_0001.JPG"));

        FileMatchStatus status = await new ContentAddressedMatcher().MatchFileAsync(
            photo,
            new BackupDestination("ssd", "SSD", _rootDir),
            new Dictionary<long, List<MediaFile>> { [PHOTO_SIZE_BYTES] = [otherPhoto] },
            mode);

        Assert.NotEqual(MediaStatus.Verified, status.Status);
    }

    // Taking one file for the other would compare it with itself and call it a copy.
    [LinuxTheory]
    [InlineData("IMG_0001.JPG", "img_0001.jpg")]
    [InlineData("img_0001.jpg", "IMG_0001.JPG")]
    public async Task DuplicateScan_DoesNotListDifferentPhotosAsCopies(string backedUpName, string otherName)
    {
        string photo = WritePhoto(_cardDir, backedUpName);
        string backup = Path.Combine(_backupDir, backedUpName);
        File.Copy(photo, backup);
        string otherPhoto = WritePhoto(_backupDir, otherName);
        DuplicateAnalyzer analyzer = new(CreateCache());

        // The second scan reads the hashes from the cache.
        for (int scan = 0; scan < 2; scan++)
        {
            DuplicateAnalysisResult result = await analyzer.AnalyzeDuplicatesAsync(
                [DescribePhoto(photo)],
                [new BackupDestination("ssd", "SSD", _backupDir)],
                new Dictionary<string, IReadOnlyList<MediaFile>>
                {
                    ["ssd"] = [DescribePhoto(backup), DescribePhoto(otherPhoto)],
                },
                VerificationMode.Full);

            Assert.Empty(result.Groups);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_rootDir, recursive: true);
    }

    private SqliteIndexCache CreateCache() => new(Path.Combine(_rootDir, "cache_index.db"));

    private Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
        VerificationMode mode) =>
        new MultiDestinationVerifier().VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", _backupDir)],
            mode,
            FilterPreset.PhotosOnly);

    private static MediaFile DescribePhoto(string path) => new(
        Path.GetFileName(path),
        path,
        PHOTO_SIZE_BYTES,
        File.GetLastWriteTimeUtc(path),
        MediaCategory.PhotoStandard);

    private static MediaFile DescribeUnread(string root, string folder) => new(
        Path.Combine(folder, "IMG_0001.JPG"),
        Path.Combine(root, folder, "IMG_0001.JPG"),
        PHOTO_SIZE_BYTES,
        DateTime.UnixEpoch,
        MediaCategory.PhotoStandard);

    private static string WritePhoto(string root, params string[] relativeParts)
    {
        string path = Path.Combine([root, .. relativeParts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] content = new byte[PHOTO_SIZE_BYTES];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }
}
