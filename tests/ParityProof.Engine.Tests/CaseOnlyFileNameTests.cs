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

        MultiDestinationVerifier verifier = new(CreateCache());

        // The first check hashes the files in parallel, so a mix-up depends on timing. The second reads the cache.
        for (int check = 0; check < 2; check++)
        {
            (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
                await VerifyAsync(verifier, mode);

            Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
            Assert.All(results, item => Assert.Equal(
                item.SourceFile.RelativePath.StartsWith("IMG_", StringComparison.Ordinal),
                item.IsFullyVerified));
        }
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
        MultiDestinationVerifier verifier = new(CreateCache());

        for (int check = 0; check < 2; check++)
        {
            (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
                await VerifyAsync(verifier, mode);

            Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
            Assert.Equal(
                [firstBackup, secondBackup],
                results.OrderBy(item => item.SourceFile.RelativePath)
                    .Select(item => item.DestinationStatuses["ssd"].MatchedFilePath));
        }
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
        MultiDestinationVerifier verifier,
        VerificationMode mode) =>
        verifier.VerifyAsync(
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
