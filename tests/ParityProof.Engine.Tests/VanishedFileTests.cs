using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;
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
        UnpluggedFolders drives = new(_cardDir, _backupDir);
        ScanEndCache cache = new(CreateCache(), drives.Unplug);

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) = await VerifyAsync(cache, mode);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.All(results, item => Assert.StartsWith(
            "I/O Error: ",
            item.DestinationStatuses["ssd"].FailureReason));

        drives.Reconnect();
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
        UnpluggedFolders card = new(_cardDir);
        ScanEndCache cache = new(CreateCache(), card.Unplug);

        (VerificationSummary summary, _) = await VerifyAsync(cache, mode);
        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);

        card.Reconnect();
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
            await new MultiDestinationVerifier(new ScanEndCache(CreateCache(), new UnpluggedFolders(unplugged).Unplug)).VerifyAsync(
                _cardDir,
                [new BackupDestination("ssd", "SSD", _backupDir), new BackupDestination("hdd", "HDD", unplugged)],
                mode,
                FilterPreset.PhotosOnly);

        VerificationResultItem result = Assert.Single(results);
        Assert.NotEqual(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.Equal(MediaStatus.Verified, result.DestinationStatuses["ssd"].Status);
        Assert.StartsWith("I/O Error: ", result.DestinationStatuses["hdd"].FailureReason);
    }

    // The scanned size no longer fits, so what is left must not be compared or stored as if it were the whole photo.
    [Theory]
    [InlineData(VerificationMode.Quick, 0)]
    [InlineData(VerificationMode.Deep, 0)]
    [InlineData(VerificationMode.Full, 0)]
    [InlineData(VerificationMode.Quick, PHOTO_SIZE_BYTES / 2)]
    [InlineData(VerificationMode.Deep, PHOTO_SIZE_BYTES / 2)]
    [InlineData(VerificationMode.Full, PHOTO_SIZE_BYTES / 2)]
    public async Task FilesCutOffDuringTheCheck_AreAnError(VerificationMode mode, int remainingBytes)
    {
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        string copy = Path.Combine(_backupDir, "IMG_0001.JPG");
        File.Copy(photo, copy);
        ScanEndCache cache = new(CreateCache(), () =>
        {
            foreach (string path in new[] { photo, copy })
            {
                using FileStream stream = File.OpenWrite(path);
                stream.SetLength(remainingBytes);
            }
        });
        MediaFile scannedPhoto = Describe(photo) with { LastWriteTimeUtc = File.GetLastWriteTimeUtc(photo) };

        (VerificationSummary summary, _) = await VerifyAsync(cache, mode);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Empty(await CreateCache().GetBatchAsync([scannedPhoto]));
    }

    [Fact]
    public async Task UnreadableBackupFile_IsTriedOnlyOnceDuringACheck()
    {
        MediaFile photo = Describe(WritePhoto(_cardDir, "IMG_0001.JPG"));
        MediaFile backupFile = Describe(Path.Combine(_backupDir, "IMG_0001.JPG"));
        ConcurrentDictionary<string, ExceptionDispatchInfo> unreadableFiles = new();
        await Assert.ThrowsAsync<FileNotFoundException>(
            () => MatchAsync(photo, [backupFile], VerificationMode.Quick, unreadableFiles));
        File.Copy(photo.FullPath, backupFile.FullPath);

        await Assert.ThrowsAsync<FileNotFoundException>(
            () => MatchAsync(photo, [backupFile], VerificationMode.Quick, unreadableFiles));
        FileMatchStatus nextCheck = await MatchAsync(photo, [backupFile], VerificationMode.Quick, new());

        Assert.Equal(MediaStatus.Verified, nextCheck.Status);
    }

    [FolderPermissionTheory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    [UnsupportedOSPlatform("windows")]
    public async Task ProtectedBackupFile_AffectsOnlyItsOwnBackup(VerificationMode mode)
    {
        string otherBackup = Directory.CreateDirectory(Path.Combine(_rootDir, "other")).FullName;
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        string protectedCopy = Path.Combine(_backupDir, "IMG_0001.JPG");
        File.Copy(photo, protectedCopy);
        File.Copy(photo, Path.Combine(otherBackup, "IMG_0001.JPG"));
        File.SetUnixFileMode(protectedCopy, UnixFileMode.None);

        (VerificationSummary summary, IReadOnlyList<VerificationResultItem> results) =
            await new MultiDestinationVerifier().VerifyAsync(
                _cardDir,
                [new BackupDestination("ssd", "SSD", _backupDir), new BackupDestination("hdd", "HDD", otherBackup)],
                mode,
                FilterPreset.PhotosOnly,
                scanDuplicates: true);

        VerificationResultItem result = Assert.Single(results);
        Assert.NotEqual(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.StartsWith("I/O Error: ", result.DestinationStatuses["ssd"].FailureReason);
        Assert.Equal(MediaStatus.Verified, result.DestinationStatuses["hdd"].Status);

        File.Copy(photo, Path.Combine(_backupDir, "RENAMED.JPG"));
        (summary, _) = await VerifyAsync(CreateCache(), mode);
        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
    }

    // The second pass of a Full check reads only files whose stored hashes of the first pass fit.
    [Fact]
    public async Task BackupFileThatVanishesBetweenThePassesOfAFullCheck_IsAnErrorUnlessAnotherFileMatches()
    {
        MediaFile photo = Describe(WritePhoto(_cardDir, "IMG_0001.JPG"));
        (ulong head, ulong tail) = ChunkReader.ComputeHeadTailHash(photo.FullPath);
        string goodCopy = Path.Combine(_backupDir, "RENAMED.JPG");
        File.Copy(photo.FullPath, goodCopy);
        List<MediaFile> goneFiles =
        [
            Describe(Path.Combine(_backupDir, "IMG_0001.JPG")) with { HeadHash = head, TailHash = tail },
            Describe(Path.Combine(_backupDir, "GONE.JPG")) with { HeadHash = head, TailHash = tail },
        ];

        FileMatchStatus status = await MatchAsync(photo, [.. goneFiles, Describe(goodCopy)], VerificationMode.Full);

        Assert.Equal(MediaStatus.Verified, status.Status);
        Assert.Equal(goodCopy, status.MatchedFilePath);
        await Assert.ThrowsAsync<FileNotFoundException>(() => MatchAsync(photo, goneFiles, VerificationMode.Full));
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
    [InlineData(VerificationMode.Quick, false)]
    [InlineData(VerificationMode.Deep, false)]
    [InlineData(VerificationMode.Full, false)]
    [InlineData(VerificationMode.Deep, true)]
    [InlineData(VerificationMode.Full, true)]
    public async Task DuplicateScan_SkipsVanishedFiles(VerificationMode mode, bool hasStoredQuickHashes)
    {
        string photo = WritePhoto(_cardDir, "IMG_0001.JPG");
        string firstCopy = Path.Combine(_backupDir, "IMG_0001.JPG");
        string secondCopy = Path.Combine(_backupDir, "IMG_0001_COPY.JPG");
        File.Copy(photo, firstCopy);
        File.Copy(photo, secondCopy);

        (ulong head, ulong tail) = ChunkReader.ComputeHeadTailHash(photo);
        MediaFile DescribeGone(string folder, string name)
        {
            MediaFile file = Describe(Path.Combine(folder, name));
            return hasStoredQuickHashes ? file with { HeadHash = head, TailHash = tail } : file;
        }

        DuplicateAnalysisResult result = await new DuplicateAnalyzer().AnalyzeDuplicatesAsync(
            [Describe(photo), DescribeGone(_cardDir, "GONE.JPG")],
            [new BackupDestination("ssd", "SSD", _backupDir)],
            new Dictionary<string, IReadOnlyList<MediaFile>>
            {
                ["ssd"] =
                [
                    Describe(firstCopy),
                    Describe(secondCopy),
                    DescribeGone(_backupDir, "GONE_1.JPG"),
                    DescribeGone(_backupDir, "GONE_2.JPG"),
                ],
            },
            mode);

        Assert.Equal(
            [firstCopy, secondCopy],
            Assert.Single(result.Groups).Files.Select(file => file.File.FullPath).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task DuplicateScan_SkipsFilesCutOffSinceTheScan(VerificationMode mode)
    {
        MediaFile photo = Describe(WritePhoto(_cardDir, "IMG_0001.JPG"));
        MediaFile firstCopy = Describe(Path.Combine(_backupDir, "IMG_0001.JPG"));
        MediaFile secondCopy = Describe(Path.Combine(_backupDir, "IMG_0001_COPY.JPG"));
        foreach (MediaFile file in new[] { photo, firstCopy, secondCopy })
        {
            File.WriteAllBytes(file.FullPath, new byte[PHOTO_SIZE_BYTES / 2]);
        }

        DuplicateAnalysisResult result = await new DuplicateAnalyzer().AnalyzeDuplicatesAsync(
            [photo],
            [new BackupDestination("ssd", "SSD", _backupDir)],
            new Dictionary<string, IReadOnlyList<MediaFile>> { ["ssd"] = [firstCopy, secondCopy] },
            mode);

        Assert.Empty(result.Groups);
    }

    [Fact]
    public void HeadTailHash_OfAMissingFile_Throws()
    {
        Assert.Throws<FileNotFoundException>(
            () => ChunkReader.ComputeHeadTailHash(Path.Combine(_cardDir, "GONE.JPG")));
    }

    [Fact]
    public void ReadPastTheEndOfAFile_Throws()
    {
        using SafeFileHandle handle = File.OpenHandle(WritePhoto(_cardDir, "IMG_0001.JPG"));

        Assert.Throws<EndOfStreamException>(
            () => ChunkReader.ReadExact(handle, new byte[100], PHOTO_SIZE_BYTES - 99));
        ChunkReader.ReadExact(handle, new byte[100], PHOTO_SIZE_BYTES - 100);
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

    private Task<FileMatchStatus> MatchAsync(
        MediaFile photo,
        List<MediaFile> backupFiles,
        VerificationMode mode,
        ConcurrentDictionary<string, ExceptionDispatchInfo>? unreadableFiles = null) =>
        new ContentAddressedMatcher().MatchFileAsync(
            photo,
            new BackupDestination("ssd", "SSD", _backupDir),
            new Dictionary<long, List<MediaFile>> { [PHOTO_SIZE_BYTES] = backupFiles },
            mode,
            unreadableFiles: unreadableFiles);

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

    private sealed class UnpluggedFolders(params string[] folders)
    {
        private const string UNPLUGGED_SUFFIX = ".unplugged";

        public void Unplug()
        {
            foreach (string folder in folders)
            {
                Directory.Move(folder, folder + UNPLUGGED_SUFFIX);
            }
        }

        public void Reconnect()
        {
            foreach (string folder in folders)
            {
                Directory.Move(folder + UNPLUGGED_SUFFIX, folder);
            }
        }
    }

    /// <summary>
    /// Runs an action once the verifier has listed all files and read their stored hashes.
    /// </summary>
    private sealed class ScanEndCache(IIndexCache inner, Action onScanEnd) : IIndexCache
    {
        public async Task<IReadOnlyDictionary<string, MediaFile>> GetBatchAsync(
            IReadOnlyList<MediaFile> files,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<string, MediaFile> cached = await inner.GetBatchAsync(files, cancellationToken);
            onScanEnd();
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
