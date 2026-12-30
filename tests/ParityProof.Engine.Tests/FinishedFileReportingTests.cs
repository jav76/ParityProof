using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
using ParityProof.Engine.Matching;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Results that the verifier reports while it is still checking other files.
/// </summary>
public sealed class FinishedFileReportingTests : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _ssdDir;
    private readonly string _nasDir;
    private readonly ReportLog _log = new();
    private readonly PauseTokenSource _pause = new();
    private readonly CancellationTokenSource _cancel = new();

    public FinishedFileReportingTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_FinishedFiles_" + Guid.NewGuid().ToString("N"));
        _cardDir = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        _ssdDir = Directory.CreateDirectory(Path.Combine(_rootDir, "ssd")).FullName;
        _nasDir = Directory.CreateDirectory(Path.Combine(_rootDir, "nas")).FullName;
    }

    [Theory]
    [InlineData(VerificationMode.SuperFast, MediaStatus.Verified)]
    [InlineData(VerificationMode.Quick, MediaStatus.Corrupt)]
    [InlineData(VerificationMode.Deep, MediaStatus.Corrupt)]
    [InlineData(VerificationMode.Full, MediaStatus.Corrupt)]
    public async Task CompletedRun_ReportsEachFileOnce_WithItsFinalResult(
        VerificationMode mode,
        MediaStatus statusOfDamagedCopy)
    {
        for (int i = 0; i < 300; i++)
        {
            WriteCardFile($"GOOD_{i:D3}.JPG", 1000 + i, _ssdDir, _nasDir);
        }

        WriteCardFile("DAMAGED.JPG", 5000, _ssdDir, _nasDir);
        File.WriteAllBytes(Path.Combine(_nasDir, "DAMAGED.JPG"), new byte[5000]);
        WriteCardFile("ON_SSD_ONLY.JPG", 6000, _ssdDir);
        WriteCardFile("NOWHERE.JPG", 7000);

        IReadOnlyList<VerificationResultItem> results = await VerifyAsync(mode);

        Assert.Equal(303, results.Count);
        FinishedFile[] finished = _log.Finished.OrderBy(file => file.Index).ToArray();
        Assert.Equal(Enumerable.Range(0, 303), finished.Select(file => file.Index));
        Assert.All(finished, file => Assert.Same(results[file.Index], file.Result));
        Assert.All(
            finished.Where(file => file.Result.SourceFile.RelativePath.StartsWith("GOOD_", StringComparison.Ordinal)),
            file => Assert.True(file.Result.IsFullyVerified));
        AssertReported("DAMAGED.JPG", ssd: MediaStatus.Verified, nas: statusOfDamagedCopy);
        AssertReported("ON_SSD_ONLY.JPG", ssd: MediaStatus.Verified, nas: MediaStatus.Missing);
        AssertReported("NOWHERE.JPG", ssd: MediaStatus.Missing, nas: MediaStatus.Missing);
    }

    // Loading stored checksums can take a while on a large card, so the layout must not wait for it.
    [Fact]
    public async Task FileList_IsReportedInResultOrder_AsSoonAsTheScanEnds()
    {
        WriteCardFile(Path.Combine("B", "IMG_0001.JPG"), 1000, _ssdDir);
        WriteCardFile(Path.Combine("A", "IMG_0002.JPG"), 2000);
        WriteCardFile(Path.Combine("A", "IMG_0001.JPG"), 3000, _ssdDir);
        IReadOnlyList<MediaFile> filesAtScanEnd = [];
        HookedCache cache = new(onScanEnd: () => filesAtScanEnd = _log.Reports.Last().Files);

        IReadOnlyList<VerificationResultItem> results = await VerifyAsync(VerificationMode.Quick, cache);

        string[] expected =
        [
            Path.Combine("A", "IMG_0001.JPG"),
            Path.Combine("A", "IMG_0002.JPG"),
            Path.Combine("B", "IMG_0001.JPG"),
        ];
        Assert.Equal(expected, filesAtScanEnd.Select(file => file.RelativePath));
        Assert.Equal(expected, results.Select(result => result.SourceFile.RelativePath));
        Assert.All(_log.Reports.Where(report => report.FinishedFiles.Count > 0), report =>
            Assert.Same(filesAtScanEnd, report.Files));
        Assert.Empty(_log.Reports.First(report => report.Files.Count > 0).FinishedFiles);
    }

    [Fact]
    public async Task CardWithoutFiles_ReportsNoFileListAndNoResults()
    {
        WriteFile(_ssdDir, "OTHER.JPG", 1000);

        Assert.Empty(await VerifyAsync(VerificationMode.Quick));

        Assert.NotEmpty(_log.Reports);
        Assert.All(_log.Reports, report => Assert.Empty(report.Files));
        Assert.Empty(_log.Finished);
    }

    [Fact]
    public async Task FinishedFiles_AreReportedWhileAnotherFileIsStillChecked()
    {
        WriteCardFile("MISSING_1.JPG", 1000);
        WriteCardFile("MISSING_2.JPG", 2000);
        WriteCardFile("SLOW.JPG", 3000, _ssdDir);
        TaskCompletionSource slowFile = new();
        HookedCache cache = new(beforeRead: _ => slowFile.Task);

        Task<IReadOnlyList<VerificationResultItem>> run = VerifyAsync(VerificationMode.Quick, cache);
        await _log.WaitForAsync(log => log.Finished.Length == 2);
        Assert.Equal(["MISSING_1.JPG", "MISSING_2.JPG"], _log.FinishedNames);
        slowFile.SetResult();
        await run;

        Assert.Equal(["MISSING_1.JPG", "MISSING_2.JPG", "SLOW.JPG"], _log.FinishedNames);
        AssertReported("SLOW.JPG", ssd: MediaStatus.Verified, nas: MediaStatus.Missing);
    }

    [Fact]
    public async Task FileThatFinishesDuringAPause_IsReportedDuringThePause()
    {
        WriteCardFile("IMG_0001.JPG", 1000, _ssdDir);
        WriteCardFile("IMG_0002.JPG", 2000, _ssdDir);
        TaskCompletionSource<string> firstRead = new();
        ConcurrentDictionary<string, TaskCompletionSource> reads = new();
        HookedCache cache = new(beforeRead: path =>
        {
            string name = Path.GetFileName(path);
            firstRead.TrySetResult(name);
            return reads.GetOrAdd(name, _ => new TaskCompletionSource()).Task;
        });

        Task<IReadOnlyList<VerificationResultItem>> run = VerifyAsync(VerificationMode.Quick, cache);
        string firstName = await firstRead.Task.WaitAsync(_timeout);
        _pause.Pause();
        await _log.WaitForAsync(log => log.Reports.Last().IsPaused);
        reads[firstName].SetResult();
        await _log.WaitForAsync(log => log.Finished.Length == 1);

        VerificationProgress report = Assert.Single(_log.Reports, report => report.FinishedFiles.Count > 0);
        Assert.True(report.IsPaused);
        Assert.Equal([firstName], _log.FinishedNames);

        foreach (string name in new[] { "IMG_0001.JPG", "IMG_0002.JPG" })
        {
            reads.GetOrAdd(name, _ => new TaskCompletionSource()).TrySetResult();
        }

        _pause.Resume();
        await run;
        Assert.Equal(["IMG_0001.JPG", "IMG_0002.JPG"], _log.FinishedNames);
    }

    // The slow file is read from the backup when the cancel arrives, and that read still succeeds.
    [Fact]
    public async Task FileThatFinishesAfterACancel_IsNotReported()
    {
        WriteCardFile("MISSING.JPG", 1000);
        WriteCardFile("SLOW.JPG", 2000, _ssdDir);
        string slowCopy = Path.Combine(_ssdDir, "SLOW.JPG");
        TaskCompletionSource slowReadStarted = new();
        TaskCompletionSource slowRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        HookedCache cache = new(beforeRead: path =>
        {
            if (path != slowCopy)
            {
                return Task.CompletedTask;
            }

            slowReadStarted.TrySetResult();
            return slowRead.Task;
        });
        int reportsAtCancel = 0;
        _log.OnReport = report =>
        {
            if (report.FinishedFiles.Count > 0)
            {
                slowReadStarted.Task.Wait(_timeout);
                _cancel.Cancel();
                reportsAtCancel = _log.Reports.Length;
                slowRead.SetResult();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VerifyAsync(VerificationMode.Quick, cache));

        Assert.Equal(["MISSING.JPG"], _log.FinishedNames);
        Assert.Equal(reportsAtCancel, _log.Reports.Length);
    }

    [Theory]
    [InlineData(VerificationMode.SuperFast)]
    [InlineData(VerificationMode.Quick)]
    public async Task CancelBeforeTheFirstResult_ReportsNoResults(VerificationMode mode)
    {
        WriteCardFile("IMG_0001.JPG", 1000, _ssdDir);
        _log.OnReport = report =>
        {
            if (report.Files.Count > 0)
            {
                _cancel.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VerifyAsync(mode));

        Assert.Empty(_log.Finished);
    }

    [Fact]
    public async Task CancelAfterTheLastResult_EndsTheRunAsCancelled()
    {
        WriteCardFile("IMG_0001.JPG", 1000, _ssdDir);
        _log.OnReport = report =>
        {
            if (report.FinishedFiles.Count > 0)
            {
                _cancel.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VerifyAsync(VerificationMode.Quick));

        Assert.Equal(["IMG_0001.JPG"], _log.FinishedNames);
        Assert.Single(_log.Reports.Last().FinishedFiles);
    }

    [Theory]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task FilesThatCannotBeRead_AreReportedOnceAsErrors(VerificationMode mode)
    {
        WriteCardFile("GOOD.JPG", 1000, _ssdDir, _nasDir);
        WriteCardFile("GONE_FROM_CARD.JPG", 2000, _ssdDir, _nasDir);
        WriteCardFile("GONE_FROM_NAS.JPG", 3000, _ssdDir, _nasDir);
        HookedCache cache = new(onScanEnd: () =>
        {
            File.Delete(Path.Combine(_cardDir, "GONE_FROM_CARD.JPG"));
            File.Delete(Path.Combine(_nasDir, "GONE_FROM_NAS.JPG"));
        });

        IReadOnlyList<VerificationResultItem> results = await VerifyAsync(mode, cache);

        Assert.Equal(["GONE_FROM_CARD.JPG", "GONE_FROM_NAS.JPG", "GOOD.JPG"], _log.FinishedNames);
        Assert.All(_log.Finished, file => Assert.Same(results[file.Index], file.Result));
        AssertReported("GOOD.JPG", ssd: MediaStatus.Verified, nas: MediaStatus.Verified);
        AssertReported("GONE_FROM_CARD.JPG", ssd: MediaStatus.Corrupt, nas: MediaStatus.Corrupt);
        AssertReported("GONE_FROM_NAS.JPG", ssd: MediaStatus.Verified, nas: MediaStatus.Corrupt);
    }

    [Fact]
    public async Task AllResults_AreReportedBeforeTheDuplicateScanStarts()
    {
        WriteCardFile("IMG_0001.JPG", 1000, _ssdDir);
        WriteCardFile("IMG_0002.JPG", 2000);
        string[] namesAtScanStart = [];
        StubDuplicateAnalyzer analyzer = new(onStart: () => namesAtScanStart = _log.FinishedNames);

        await VerifyAsync(VerificationMode.Quick, duplicateAnalyzer: analyzer);

        Assert.Equal(["IMG_0001.JPG", "IMG_0002.JPG"], namesAtScanStart);
        Assert.Equal(["IMG_0001.JPG", "IMG_0002.JPG"], _log.FinishedNames);
    }

    public void Dispose()
    {
        _cancel.Dispose();
        Directory.Delete(_rootDir, recursive: true);
    }

    private async Task<IReadOnlyList<VerificationResultItem>> VerifyAsync(
        VerificationMode mode,
        IIndexCache? cache = null,
        IDuplicateAnalyzer? duplicateAnalyzer = null)
    {
        IVerificationEngine engine = new MultiDestinationVerifier(cache, duplicateAnalyzer);
        (_, IReadOnlyList<VerificationResultItem> results) = await engine.VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", _ssdDir), new BackupDestination("nas", "NAS", _nasDir)],
            mode,
            FilterPreset.PhotosOnly,
            _log,
            _cancel.Token,
            _pause.Token,
            scanDuplicates: duplicateAnalyzer is not null).WaitAsync(_timeout);
        return results;
    }

    private void AssertReported(string name, MediaStatus ssd, MediaStatus nas)
    {
        FinishedFile file = Assert.Single(_log.Finished, file => file.Result.SourceFile.RelativePath == name);
        Assert.Equal(ssd, file.Result.DestinationStatuses["ssd"].Status);
        Assert.Equal(nas, file.Result.DestinationStatuses["nas"].Status);
    }

    private void WriteCardFile(string relativePath, int size, params string[] backups)
    {
        string cardPath = WriteFile(_cardDir, relativePath, size);
        foreach (string backup in backups)
        {
            string copy = Path.Combine(backup, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(cardPath, copy);
        }
    }

    private static string WriteFile(string folder, string relativePath, int size)
    {
        string path = Path.Combine(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] content = new byte[size];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }

    private sealed class ReportLog : IProgress<VerificationProgress>
    {
        private readonly ConcurrentQueue<VerificationProgress> _reports = new();

        /// <summary>
        /// Runs on the thread that reports, after the report was added.
        /// </summary>
        public Action<VerificationProgress>? OnReport { get; set; }

        public VerificationProgress[] Reports => _reports.ToArray();

        public FinishedFile[] Finished => Reports.SelectMany(report => report.FinishedFiles).ToArray();

        public string[] FinishedNames => Finished
            .Select(file => file.Result.SourceFile.RelativePath)
            .Order(StringComparer.Ordinal)
            .ToArray();

        public void Report(VerificationProgress value)
        {
            _reports.Enqueue(value);
            OnReport?.Invoke(value);
        }

        public async Task WaitForAsync(Func<ReportLog, bool> condition)
        {
            using CancellationTokenSource timeout = new(_timeout);
            while (!condition(this))
            {
                await Task.Delay(5, timeout.Token);
            }
        }
    }

    /// <summary>
    /// An empty cache that runs an action when the scan has ended, and waits before a file is read for the first time.
    /// </summary>
    private sealed class HookedCache(Action? onScanEnd = null, Func<string, Task>? beforeRead = null) : IIndexCache
    {
        public Task<IReadOnlyDictionary<string, MediaFile>> GetBatchAsync(
            IReadOnlyList<MediaFile> files,
            CancellationToken cancellationToken = default)
        {
            onScanEnd?.Invoke();
            return Task.FromResult<IReadOnlyDictionary<string, MediaFile>>(new Dictionary<string, MediaFile>());
        }

        public async Task<MediaFile?> GetAsync(
            string filePath,
            long fileLength,
            DateTime lastWriteTimeUtc,
            CancellationToken cancellationToken = default)
        {
            if (beforeRead is not null)
            {
                await beforeRead(filePath);
            }

            return null;
        }

        public Task UpsertBatchAsync(IEnumerable<MediaFile> files, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<MediaFile>> GetByLengthAsync(
            long fileLength,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MediaFile>>([]);

        public Task ClearAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubDuplicateAnalyzer(Action onStart) : IDuplicateAnalyzer
    {
        public Task<DuplicateAnalysisResult> AnalyzeDuplicatesAsync(
            IReadOnlyList<MediaFile> sourceFiles,
            IReadOnlyList<BackupDestination> destinations,
            IReadOnlyDictionary<string, IReadOnlyList<MediaFile>> destinationFiles,
            VerificationMode mode,
            IProgress<VerificationProgress>? progress = null,
            CancellationToken cancellationToken = default,
            PauseToken pauseToken = default)
        {
            onStart();
            return Task.FromResult(DuplicateAnalysisResult.Empty);
        }
    }
}
