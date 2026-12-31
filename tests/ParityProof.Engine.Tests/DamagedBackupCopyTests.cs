using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Cache;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Transfer;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// A backup copy that is damaged only in the middle, from the check that finds it to the check after the copy.
/// </summary>
public sealed class DamagedBackupCopyTests : IDisposable
{
    private const string PHOTO = "IMG_0001.CR3";
    private const string GOOD_COPY = "IMG_0001_1.CR3";
    private const int SMALL_PHOTO_BYTES = 300 * 1024;

    // Over 4 MB, a Deep Probe reads only samples. One of them is in the middle.
    private const int SAMPLED_PHOTO_BYTES = 5 * 1024 * 1024;

    private static readonly DateTime _takenUtc = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _backupDir;

    public DamagedBackupCopyTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_Damaged_" + Guid.NewGuid().ToString("N"));
        _cardDir = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        _backupDir = Directory.CreateDirectory(Path.Combine(_rootDir, "ssd")).FullName;
    }

    [Theory]
    [InlineData(VerificationMode.Deep, SMALL_PHOTO_BYTES, false)]
    [InlineData(VerificationMode.Deep, SAMPLED_PHOTO_BYTES, false)]
    [InlineData(VerificationMode.Full, SMALL_PHOTO_BYTES, false)]
    [InlineData(VerificationMode.Full, SAMPLED_PHOTO_BYTES, true)]
    public void CopyAfterACheckThatFoundDamage_PutsAGoodCopyBesideTheDamagedOne(
        VerificationMode mode,
        int photoBytes,
        bool afterAQuickCheck)
    {
        UiThreadSimulator.Run(async () =>
        {
            byte[] photo = WritePhoto(_cardDir, PHOTO, photoBytes);
            byte[] damaged = WriteDamagedCopy(photo);
            using MainViewModel vm = CreateViewModel();
            if (afterAQuickCheck)
            {
                await CheckAsync(vm, VerificationMode.Quick);
                Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            }

            await CheckAsync(vm, mode);
            Assert.Equal(1, vm.CorruptCount);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal([PHOTO, GOOD_COPY], GetFiles(_backupDir));
            Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(_backupDir, PHOTO)));
            Assert.Equal(photo, File.ReadAllBytes(Path.Combine(_backupDir, GOOD_COPY)));

            VerdictTestHarness.AssertNotice(
                vm,
                NoticeSeverity.Warning,
                "IMG_0001.CR3 on 'ssd' differs from the card and may be damaged. It was kept, and the new copy is next to it " +
                "as IMG_0001_1.CR3.");
            AssertInspectorNamesTheDamagedFile(vm);

            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Null(vm.Notice);
            AssertInspectorNamesTheDamagedFile(vm);
        });
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public void CopyToTwoBackups_LeavesTheGoodCopyOnTheOtherOneAlone(VerificationMode mode)
    {
        UiThreadSimulator.Run(async () =>
        {
            byte[] photo = WritePhoto(_cardDir, PHOTO, SMALL_PHOTO_BYTES);
            string otherBackup = Directory.CreateDirectory(Path.Combine(_rootDir, "usb-stick")).FullName;
            WriteFile(otherBackup, PHOTO, photo);
            using MainViewModel vm = CreateViewModel();
            vm.Setup.AddDestination(otherBackup);
            await CheckAsync(vm, mode);
            Assert.Equal(1, vm.PartialCount);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.Equal([PHOTO], GetFiles(_backupDir));
            Assert.Equal([PHOTO], GetFiles(otherBackup));
            Assert.Null(vm.Notice);
        });
    }

    [Fact]
    public void SeveralDamagedCopies_AreCountedPerBackup()
    {
        UiThreadSimulator.Run(async () =>
        {
            string otherBackup = Directory.CreateDirectory(Path.Combine(_rootDir, "usb-stick")).FullName;
            foreach (string name in new[] { PHOTO, "IMG_0002.CR3" })
            {
                WriteFile(_backupDir, name, Damage(WritePhoto(_cardDir, name, SMALL_PHOTO_BYTES)));
            }

            WriteFile(otherBackup, PHOTO, File.ReadAllBytes(Path.Combine(_backupDir, PHOTO)));
            using MainViewModel vm = CreateViewModel();
            vm.Setup.AddDestination(otherBackup);
            await CheckAsync(vm, VerificationMode.Full);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            VerdictTestHarness.AssertNotice(
                vm,
                NoticeSeverity.Warning,
                "2 files on 'ssd' and 1 file on 'usb-stick' differ from the card and may be damaged. They were kept, and the " +
                "new copies are next to them with a number in the name, for example IMG_0001_1.CR3.");
        });
    }

    [Theory]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task RepeatedCopyWithTheSameFindings_KeepsTheFirstGoodCopy(VerificationMode mode)
    {
        WriteDamagedCopy(WritePhoto(_cardDir, PHOTO, SMALL_PHOTO_BYTES));
        (MediaFile[] files, CheckFindings findings) = await FindProblemsAsync(mode);

        CopyBatchResult first = await new MediaCopier().CopyMissingFilesAsync(files, _backupDir, findings: findings);
        CopyBatchResult second = await new MediaCopier().CopyMissingFilesAsync(files, _backupDir, findings: findings);

        Assert.Equal((1, 0), (first.CopiedCount, first.SkippedCount));
        Assert.Equal((0, 1), (second.CopiedCount, second.SkippedCount));
        Assert.Equal([PHOTO, GOOD_COPY], GetFiles(_backupDir));
    }

    [Theory]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task DamagedRenamedCopy_DoesNotCountAsAGoodOne(VerificationMode mode)
    {
        byte[] photo = WritePhoto(_cardDir, PHOTO, SMALL_PHOTO_BYTES);
        byte[] damaged = WriteDamagedCopy(photo);
        WriteFile(_backupDir, GOOD_COPY, damaged);
        (MediaFile[] files, CheckFindings findings) = await FindProblemsAsync(mode);

        await new MediaCopier().CopyMissingFilesAsync(files, _backupDir, findings: findings);

        Assert.Equal([PHOTO, GOOD_COPY, "IMG_0001_2.CR3"], GetFiles(_backupDir));
        Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(_backupDir, GOOD_COPY)));
        Assert.Equal(photo, File.ReadAllBytes(Path.Combine(_backupDir, "IMG_0001_2.CR3")));
    }

    // The check reports a read error without a path, so the copy has to find out by itself which file cannot be read.
    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task UnreadableBackupCopy_GetsAGoodOneBesideIt(VerificationMode mode)
    {
        byte[] photo = WritePhoto(_cardDir, PHOTO, SMALL_PHOTO_BYTES);
        WriteFile(_backupDir, PHOTO, photo);
        using FileStream unreadable = new(Path.Combine(_backupDir, PHOTO), FileMode.Open, FileAccess.Read, FileShare.None);
        (MediaFile[] files, CheckFindings findings) = await FindProblemsAsync(mode);

        CopyBatchResult result = await new MediaCopier().CopyMissingFilesAsync(files, _backupDir, findings: findings);

        Assert.Empty(result.Failures);
        Assert.Equal(photo, File.ReadAllBytes(Path.Combine(_backupDir, GOOD_COPY)));
        Assert.Empty((await FindProblemsAsync(mode)).Files);
    }

    // After a read error, for example from a loose cable, the good files on that backup must not all be copied again.
    [Fact]
    public async Task ReadErrorThatIsGoneAtTheCopy_LeavesTheFileAlone()
    {
        WriteFile(_backupDir, PHOTO, WritePhoto(_cardDir, PHOTO, SMALL_PHOTO_BYTES));
        MediaFile[] files;
        CheckFindings findings;
        using (new FileStream(Path.Combine(_backupDir, PHOTO), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (files, findings) = await FindProblemsAsync(VerificationMode.Full);
        }

        CopyBatchResult result = await new MediaCopier().CopyMissingFilesAsync(files, _backupDir, findings: findings);

        Assert.Equal((0, 1), (result.CopiedCount, result.SkippedCount));
        Assert.Equal([PHOTO], GetFiles(_backupDir));
    }

    [Theory]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task NewCopyThatTheDriveDamagesInTheMiddle_IsNotKept(VerificationMode mode)
    {
        byte[] damaged = WriteDamagedCopy(WritePhoto(_cardDir, PHOTO, SMALL_PHOTO_BYTES));
        (MediaFile[] files, CheckFindings findings) = await FindProblemsAsync(mode);

        CopyBatchResult result = await new MediaCopier(new DamagingDrive()).CopyMissingFilesAsync(
            files,
            _backupDir,
            findings: findings);

        Assert.Contains("hash verification failed", Assert.Single(result.Failures).ErrorMessage);
        Assert.Empty(result.KeptFiles);
        Assert.Equal([PHOTO], GetFiles(_backupDir));
        Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(_backupDir, PHOTO)));
    }

    // The middle changes after the check, which only a second deep read of a file that the check verified would notice.
    [Fact]
    public async Task FileThatTheCheckVerified_IsNotReadCompletelyAgain()
    {
        byte[] photo = WritePhoto(_cardDir, PHOTO, SMALL_PHOTO_BYTES);
        WriteFile(_backupDir, PHOTO, photo);
        string otherBackup = Directory.CreateDirectory(Path.Combine(_rootDir, "usb-stick")).FullName;
        (MediaFile[] files, CheckFindings findings) = await FindProblemsAsync(VerificationMode.Full, otherBackup);
        WriteDamagedCopy(photo);

        await new MediaCopier().CopyMissingFilesAsync(files, [_backupDir, otherBackup], findings: findings);

        Assert.Equal([PHOTO], GetFiles(_backupDir));
        Assert.Equal([PHOTO], GetFiles(otherBackup));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_rootDir, recursive: true);
    }

    private MainViewModel CreateViewModel()
    {
        MainViewModel vm = TestViewModel.Create(
            new MultiDestinationVerifier(new SqliteIndexCache(Path.Combine(_rootDir, "cache_index.db"))),
            copier: new MediaCopier());
        vm.Setup.SourcePath = _cardDir;
        vm.Setup.AddDestination(_backupDir);
        return vm;
    }

    private static async Task CheckAsync(MainViewModel vm, VerificationMode mode)
    {
        vm.Setup.SelectedMode = mode;
        await vm.VerifyCommand.ExecuteAsync(null);
    }

    private async Task<(MediaFile[] Files, CheckFindings Findings)> FindProblemsAsync(
        VerificationMode mode,
        string? otherBackup = null)
    {
        List<BackupDestination> backups = [new BackupDestination("ssd", "SSD", _backupDir)];
        if (otherBackup is not null)
        {
            backups.Add(new BackupDestination("usb", "USB", otherBackup));
        }

        (_, IReadOnlyList<VerificationResultItem> results) = await new MultiDestinationVerifier().VerifyAsync(
            _cardDir,
            backups,
            mode,
            FilterPreset.PhotosOnly);
        MediaFile[] files = results.Where(result => !result.IsFullyVerified).Select(result => result.SourceFile).ToArray();
        return (files, new CheckFindings(mode, results));
    }

    private void AssertInspectorNamesTheDamagedFile(MainViewModel vm)
    {
        DestinationComparisonViewModel backup = Assert.Single(Assert.Single(vm.AllItems).DestinationComparisons);
        Assert.Equal(StatusKind.Verified, backup.StatusKind);
        Assert.Equal(Path.Combine(_backupDir, GOOD_COPY), backup.MatchedFilePath);
        Assert.Equal(Path.Combine(_backupDir, PHOTO), backup.DifferingFilePath);
    }

    private static byte[] WritePhoto(string folder, string name, int length)
    {
        byte[] content = new byte[length];
        Random.Shared.NextBytes(content);
        WriteFile(folder, name, content);
        return content;
    }

    // Damage on a drive leaves the time of the file as it was.
    private byte[] WriteDamagedCopy(byte[] photo)
    {
        byte[] damaged = Damage(photo);
        WriteFile(_backupDir, PHOTO, damaged);
        return damaged;
    }

    private static byte[] Damage(byte[] photo)
    {
        byte[] damaged = photo.ToArray();
        damaged[damaged.Length / 2] ^= 0x01;
        return damaged;
    }

    private static void WriteFile(string folder, string name, byte[] content)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, _takenUtc);
    }

    private static string[] GetFiles(string folder) => Directory.GetFiles(folder)
        .Select(path => Path.GetFileName(path))
        .Order(StringComparer.Ordinal)
        .ToArray();

    private sealed class DamagingDrive : ICopyCommitOperations
    {
        private readonly DurableCommitOperations _inner = new();

        public void FlushToDisk(FileStream tempStream)
        {
            tempStream.Position = tempStream.Length / 2;
            tempStream.WriteByte(0);
            tempStream.WriteByte(1);
            _inner.FlushToDisk(tempStream);
        }

        public (ulong HeadHash, ulong TailHash) ReadBackHeadTail(string tempPath) => _inner.ReadBackHeadTail(tempPath);

        public Task<ulong> ReadBackFullHashAsync(string tempPath, CancellationToken cancellationToken) =>
            _inner.ReadBackFullHashAsync(tempPath, cancellationToken);

        public void Rename(string tempPath, string finalPath) => _inner.Rename(tempPath, finalPath);

        public void FlushDirectory(string directoryPath) => _inner.FlushDirectory(directoryPath);
    }
}
