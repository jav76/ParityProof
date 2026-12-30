using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Engine.Cache;
using ParityProof.Engine.IO;
using ParityProof.Engine.Matching;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Files that disappear between the scan and the check, as they do when a drive or hub is unplugged. The photos all
/// have the same size, as uncompressed RAW files do, so only their contents tell them apart.
/// </summary>
public sealed class VanishedFileTests : IDisposable
{
    private const int PHOTO_SIZE_BYTES = 200_000;

    // Reports a size of 4096 bytes and then ends after a few, like a file that is cut off while it is read.
    private const string FILE_THAT_ENDS_EARLY = "/sys/class/net/lo/mtu";

    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _backupDir;

    public VanishedFileTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_Vanished_" + Guid.NewGuid().ToString("N"));
        _cardDir = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        _backupDir = Directory.CreateDirectory(Path.Combine(_rootDir, "backup")).FullName;
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task CardAndBackupUnpluggedDuringTheCheck_IsUnsafe_AlsoAfterReconnecting(VerificationMode mode)
    {
        WritePhoto(_cardDir, "IMG_0001.JPG");
        WritePhoto(_cardDir, "IMG_0002.JPG");
        WritePhoto(_backupDir, "OTHER.JPG");
        UnpluggingCache cache = new(CreateCache(), _cardDir, _backupDir);

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync(cache, mode);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.All(results, item => Assert.StartsWith(
            "I/O Error: ",
            item.DestinationStatuses["ssd"].FailureReason));

        cache.Reconnect();
        (summary, _) = await VerifyAsync(CreateCache(), mode);
        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task CardUnpluggedDuringTheCheck_IsVerifiedAfterReconnecting(VerificationMode mode)
    {
        File.Copy(WritePhoto(_cardDir, "IMG_0001.JPG"), Path.Combine(_backupDir, "IMG_0001.JPG"));
        UnpluggingCache cache = new(CreateCache(), _cardDir);

        (VerificationSummary summary, _) = await VerifyAsync(cache, mode);
        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);

        cache.Reconnect();
        (summary, _) = await VerifyAsync(CreateCache(), mode);
        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task OneOfTwoBackupsUnplugged_KeepsTheResultOfTheOther(VerificationMode mode)
    {
        string unplugged = Directory.CreateDirectory(Path.Combine(_rootDir, "unplugged")).FullName;
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        File.Copy(photo, Path.Combine(_backupDir, "IMG_0001.JPG"));
        File.Copy(photo, Path.Combine(unplugged, "IMG_0001.JPG"));

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
            await new MultiDestinationVerifier(new UnpluggingCache(CreateCache(), unplugged)).VerifyAsync(
                _cardDir,
                [new BackupDestination("ssd", "SSD", _backupDir), new BackupDestination("hdd", "HDD", unplugged)],
                mode,
                FilterPreset.PhotosOnly);

        VerificationResultItem result = Assert.Single(results);
        Assert.NotEqual(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.Equal(MediaStatus.Verified, result.DestinationStatuses["ssd"].Status);
        Assert.StartsWith("I/O Error: ", result.DestinationStatuses["hdd"].FailureReason);
    }

    // A file deleted from the backup says nothing about the good copy next to it.
    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task VanishedBackupFile_DoesNotHideAGoodCopy(VerificationMode mode)
    {
        MediaFile photo = Describe(WritePhoto(_cardDir, "IMG_0001.JPG"));
        string goodCopy = Path.Combine(_backupDir, "RENAMED.JPG");
        File.Copy(photo.FullPath, goodCopy);

        FileMatchStatus status = await MatchAsync(
            photo,
            [Describe(Path.Combine(_backupDir, "GONE.JPG")), Describe(goodCopy)],
            mode);

        Assert.Equal(MediaStatus.Verified, status.Status);
        Assert.Equal(goodCopy, status.MatchedFilePath);
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task VanishedBackupFile_WithoutAnotherCopy_IsAnError(VerificationMode mode)
    {
        MediaFile photo = Describe(WritePhoto(_cardDir, "IMG_0001.JPG"));
        MediaFile otherPhoto = Describe(WritePhoto(_backupDir, "OTHER.JPG"));

        await Assert.ThrowsAsync<FileNotFoundException>(() => MatchAsync(
            photo,
            [Describe(Path.Combine(_backupDir, "IMG_0001.JPG")), otherPhoto],
            mode));
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task DuplicateScan_SkipsVanishedFiles(VerificationMode mode)
    {
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        string firstCopy = Path.Combine(_backupDir, "IMG_0001.JPG");
        string secondCopy = Path.Combine(_backupDir, "IMG_0001_COPY.JPG");
        File.Copy(photo, firstCopy);
        File.Copy(photo, secondCopy);

        DuplicateAnalysisResult result = await new DuplicateAnalyzer().AnalyzeDuplicatesAsync(
            [Describe(photo), Describe(Path.Combine(_cardDir, "GONE.JPG"))],
            [new BackupDestination("ssd", "SSD", _backupDir)],
            new Dictionary<string, IReadOnlyList<MediaFile>>
            {
                ["ssd"] =
                [
                    Describe(firstCopy),
                    Describe(secondCopy),
                    Describe(Path.Combine(_backupDir, "GONE_1.JPG")),
                    Describe(Path.Combine(_backupDir, "GONE_2.JPG")),
                ],
            },
            mode);

        Assert.Equal(
            [firstCopy, secondCopy],
            Assert.Single(result.Groups).Files.Select(file => file.File.FullPath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void HeadTailHash_OfAMissingFile_Throws()
    {
        Assert.Throws<FileNotFoundException>(
            () => ChunkReader.ComputeHeadTailHash(Path.Combine(_cardDir, "GONE.JPG")));
    }

    [LinuxSpecialFileFact(FILE_THAT_ENDS_EARLY)]
    public async Task FileThatEndsEarly_HasNoHash()
    {
        Assert.Throws<EndOfStreamException>(() => ChunkReader.ComputeHeadTailHash(FILE_THAT_ENDS_EARLY));
        Assert.Throws<EndOfStreamException>(() => DeepProbeHasher.ComputeDeepHash(FILE_THAT_ENDS_EARLY));
        await Assert.ThrowsAsync<EndOfStreamException>(
            () => AsyncDoubleBufferedFileHasher.ComputeHashAsync(FILE_THAT_ENDS_EARLY));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_rootDir, recursive: true);
    }

    private SqliteIndexCache CreateCache() => new(Path.Combine(_rootDir, "cache_index.db"));

    private Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
        IIndexCache cache,
        VerificationMode mode) =>
        new MultiDestinationVerifier(cache).VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", _backupDir)],
            mode,
            FilterPreset.PhotosOnly);

    private Task<FileMatchStatus> MatchAsync(MediaFile photo, List<MediaFile> backupFiles, VerificationMode mode) =>
        new ContentAddressedMatcher().MatchFileAsync(
            photo,
            new BackupDestination("ssd", "SSD", _backupDir),
            new Dictionary<long, List<MediaFile>> { [PHOTO_SIZE_BYTES] = backupFiles },
            mode);

    private static MediaFile Describe(string path) => new(
        Path.GetFileName(path),
        path,
        PHOTO_SIZE_BYTES,
        DateTime.UnixEpoch,
        MediaCategory.PhotoStandard);

    private static string WritePhoto(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        byte[] content = new byte[PHOTO_SIZE_BYTES];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>
    /// Makes folders disappear once the verifier has listed their files and read their stored hashes.
    /// </summary>
    private sealed class UnpluggingCache(IIndexCache inner, params string[] folders) : IIndexCache
    {
        private const string UNPLUGGED_SUFFIX = ".unplugged";

        public void Reconnect()
        {
            foreach (string folder in folders)
            {
                Directory.Move(folder + UNPLUGGED_SUFFIX, folder);
            }
        }

        public async Task<IReadOnlyDictionary<string, MediaFile>> GetBatchAsync(
            IReadOnlyList<MediaFile> files,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<string, MediaFile> cached = await inner.GetBatchAsync(files, cancellationToken);
            foreach (string folder in folders)
            {
                Directory.Move(folder, folder + UNPLUGGED_SUFFIX);
            }

            return cached;
        }

        public Task<MediaFile?> GetAsync(
            string filePath,
            long fileLength,
            DateTime lastWriteTimeUtc,
            CancellationToken cancellationToken = default) =>
            inner.GetAsync(filePath, fileLength, lastWriteTimeUtc, cancellationToken);

        public Task UpsertBatchAsync(IEnumerable<MediaFile> files, CancellationToken cancellationToken = default) =>
            inner.UpsertBatchAsync(files, cancellationToken);

        public Task<IReadOnlyList<MediaFile>> GetByLengthAsync(
            long fileLength,
            CancellationToken cancellationToken = default) =>
            inner.GetByLengthAsync(fileLength, cancellationToken);

        public Task ClearAsync(CancellationToken cancellationToken = default) => inner.ClearAsync(cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
