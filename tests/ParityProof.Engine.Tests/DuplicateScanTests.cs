using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
using ParityProof.Engine.Matching;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class DuplicateScanTests : IDisposable
{
    private const string SOURCE_PHASE = "Scanning Source Directory...";
    private const string SSD_PHASE = "Indexing: SSD";
    private const string NAS_PHASE = "Indexing: NAS";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private readonly string _testDir;
    private readonly string _cardDir;
    private readonly BackupDestination _ssd;
    private readonly BackupDestination _nas;
    private readonly GatedDuplicateAnalyzer _analyzer = new(new DuplicateAnalyzer());
    private readonly DuplicateScan _scan;

    public DuplicateScanTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "ParityProof_DuplicateScan_" + Guid.NewGuid().ToString("N"));
        _cardDir = CreateDirectory("card");
        _ssd = new BackupDestination("ssd-id", "SSD", CreateDirectory("ssd"));
        _nas = new BackupDestination("nas-id", "NAS", CreateDirectory("nas"));
        _scan = new DuplicateScan(_analyzer);
    }

    [Fact]
    public async Task RunAsync_FileStoredTwice_ReturnsTheDuplicates()
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "copy.JPG", fill: 1);
        WriteFile(_nas.RootPath, "IMG_0001.JPG", fill: 1);

        DuplicateScanResult result = await RunAsync();

        Assert.True(result.HasSourceMedia);
        DuplicateGroup group = Assert.Single(result.Analysis.Groups);
        Assert.Equal(
            new[] { "nas-id", "ssd-id", "ssd-id" },
            group.Files.Select(file => file.DestinationId).Order(StringComparer.Ordinal));
        Assert.Equal(2, result.CheckedBackupCount);
    }

    [Fact]
    public async Task RunAsync_NoDuplicates_ReturnsAnEmptyAnalysis()
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);

        DuplicateScanResult result = await RunAsync();

        Assert.True(result.HasSourceMedia);
        Assert.Empty(result.Analysis.Groups);
        Assert.Equal(2, result.CheckedBackupCount);
    }

    [Theory]
    [InlineData(VerificationMode.SuperFast, 1)]
    [InlineData(VerificationMode.Quick, 0)]
    public async Task RunAsync_SameSizeButDifferentContent_IsJudgedByTheGivenMode(
        VerificationMode mode,
        int expectedGroupCount)
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "other1.JPG", fill: 2);
        WriteFile(_ssd.RootPath, "other2.JPG", fill: 3);

        DuplicateScanResult result = await RunAsync(mode: mode);

        Assert.Equal(expectedGroupCount, result.Analysis.Groups.Count);
    }

    [Fact]
    public async Task RunAsync_NoCardMediaMatchesThePreset_SkipsTheBackups()
    {
        BackupDestination unplugged = _nas with { RootPath = Path.Combine(_testDir, "unplugged") };
        WriteFile(_cardDir, "CLIP_0001.MOV", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);
        ConcurrentQueue<string> phases = new();

        DuplicateScanResult result = await RunAsync(
            destinations: new[] { _ssd, unplugged },
            onProgress: progress => phases.Enqueue(progress.Phase));

        Assert.False(result.HasSourceMedia);
        Assert.Same(DuplicateAnalysisResult.Empty, result.Analysis);
        Assert.Equal(1, result.CheckedBackupCount);
        Assert.All(phases, phase => Assert.StartsWith(SOURCE_PHASE, phase));
        Assert.False(_analyzer.Entered.IsCompleted);
    }

    [Fact]
    public async Task RunAsync_DisconnectedBackup_IsNotCountedAsChecked()
    {
        BackupDestination unplugged = _nas with { RootPath = Path.Combine(_testDir, "unplugged") };
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "copy.JPG", fill: 1);

        DuplicateScanResult result = await RunAsync(destinations: new[] { _ssd, unplugged });

        Assert.Single(result.Analysis.Groups);
        Assert.Equal(1, result.CheckedBackupCount);
    }

    [Fact]
    public async Task RunAsync_ReportsTheSourceThenEachBackupByName()
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);
        ConcurrentQueue<string> phases = new();

        await RunAsync(onProgress: progress => phases.Enqueue(progress.Phase));

        List<string> reported = phases.ToList();
        int sourceComplete = reported.IndexOf($"{SOURCE_PHASE} Complete (1 files found)");
        int firstBackup = reported.FindIndex(phase => phase.StartsWith("Indexing: ", StringComparison.Ordinal));
        Assert.InRange(sourceComplete, 0, firstBackup - 1);
        Assert.Contains($"{SSD_PHASE} Complete (1 files found)", reported);
        Assert.Contains($"{NAS_PHASE} Complete (0 files found)", reported);
    }

    [Fact]
    public async Task RunAsync_LiveBackupTelemetry_NamesTheBackupInsteadOfTheCard()
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);
        using ManualResetEventSlim liveReported = new();
        VerificationProgress? live = null;

        // Only the scanner's periodic reports carry telemetry, so the file report holds the scan open until one arrives.
        await RunAsync(onProgress: progress =>
        {
            if (!progress.Phase.StartsWith($"{SSD_PHASE} (", StringComparison.Ordinal))
            {
                return;
            }

            if (progress.SourceTelemetry is null && progress.DestinationTelemetries is null)
            {
                liveReported.Wait(_timeout);
                return;
            }

            live = progress;
            liveReported.Set();
        });

        Assert.NotNull(live);
        Assert.Null(live.SourceTelemetry);
        Assert.NotNull(live.DestinationTelemetries);
        DestinationTelemetryInfo backup = Assert.Single(live.DestinationTelemetries);
        Assert.Equal("ssd-id", backup.DestinationId);
        Assert.Equal("SSD", backup.DestinationName);
    }

    [Fact]
    public async Task RunAsync_ScansTheBackupsAtTheSameTime()
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        using CountdownEvent bothScanning = new(2);
        ConcurrentDictionary<string, bool> metTheOther = new();

        // Each backup holds its first report until the other one has started.
        await RunAsync(onProgress: progress =>
        {
            string backup = progress.Phase.Split(" Complete")[0].Split(" (")[0];
            if (backup is SSD_PHASE or NAS_PHASE && metTheOther.TryAdd(backup, false))
            {
                bothScanning.Signal();
                metTheOther[backup] = bothScanning.Wait(_timeout);
            }
        });

        Assert.True(metTheOther[SSD_PHASE]);
        Assert.True(metTheOther[NAS_PHASE]);
    }

    [Fact]
    public async Task RunAsync_AlreadyCancelled_ThrowsBeforeTheFirstScan()
    {
        // Scanning a missing folder returns an empty list without looking at the token.
        string missingCard = Path.Combine(_testDir, "missing");
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _scan.RunAsync(
            missingCard,
            new[] { _ssd, _nas },
            VerificationMode.Quick,
            FilterPreset.PhotosOnly,
            cancellationToken: cancellation.Token));
    }

    [Theory]
    [InlineData(SOURCE_PHASE)]
    [InlineData(SSD_PHASE)]
    public async Task RunAsync_CancelledDuringAScan_ThrowsWithoutAnalyzing(string cancelledPhase)
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);
        using CancellationTokenSource cancellation = new();
        ConcurrentQueue<string> phases = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(
            onProgress: progress =>
            {
                phases.Enqueue(progress.Phase);
                if (progress.Phase.StartsWith(cancelledPhase, StringComparison.Ordinal))
                {
                    cancellation.Cancel();
                }
            },
            cancellationToken: cancellation.Token));

        Assert.DoesNotContain(
            phases,
            phase => phase.StartsWith($"{cancelledPhase} Complete", StringComparison.Ordinal));
        Assert.False(_analyzer.Entered.IsCompleted);
    }

    [Fact]
    public async Task RunAsync_CancelledDuringTheAnalysis_Throws()
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        using CancellationTokenSource cancellation = new();
        _analyzer.Gate.Close();

        Task<DuplicateScanResult> run = RunAsync(cancellationToken: cancellation.Token);
        await _analyzer.Entered.WaitAsync(_timeout);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(_timeout));
    }

    [Theory]
    [InlineData(SOURCE_PHASE)]
    [InlineData(SSD_PHASE)]
    public async Task RunAsync_PausedDuringAScan_ReportsItAndFinishesAfterResuming(string pausedPhase)
    {
        WriteFile(_cardDir, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "IMG_0001.JPG", fill: 1);
        WriteFile(_ssd.RootPath, "copy.JPG", fill: 1);
        PauseTokenSource pause = new();
        object pauseLock = new();
        bool pausedReported = false;

        Task<DuplicateScanResult> run = RunAsync(
            onProgress: progress =>
            {
                if (!progress.Phase.StartsWith(pausedPhase, StringComparison.Ordinal))
                {
                    return;
                }

                // Reports come from several threads. Without the lock, a late one could pause again after the resume.
                lock (pauseLock)
                {
                    if (progress.IsPaused)
                    {
                        pausedReported = true;
                        pause.Resume();
                    }
                    else if (!pausedReported)
                    {
                        pause.Pause();
                    }
                }
            },
            pauseToken: pause.Token);
        DuplicateScanResult result = await run.WaitAsync(_timeout);

        Assert.True(pausedReported);
        Assert.Single(result.Analysis.Groups);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_testDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private Task<DuplicateScanResult> RunAsync(
        IReadOnlyList<BackupDestination>? destinations = null,
        VerificationMode mode = VerificationMode.Quick,
        Action<VerificationProgress>? onProgress = null,
        CancellationToken cancellationToken = default,
        PauseToken pauseToken = default) =>
        _scan.RunAsync(
            _cardDir,
            destinations ?? new[] { _ssd, _nas },
            mode,
            FilterPreset.PhotosOnly,
            new SynchronousProgress(onProgress ?? (_ => { })),
            cancellationToken,
            pauseToken);

    private string CreateDirectory(string name) =>
        Directory.CreateDirectory(Path.Combine(_testDir, name)).FullName;

    private static void WriteFile(string directory, string fileName, byte fill)
    {
        byte[] content = new byte[1024];
        Array.Fill(content, fill);
        File.WriteAllBytes(Path.Combine(directory, fileName), content);
    }

    private sealed class SynchronousProgress : IProgress<VerificationProgress>
    {
        private readonly Action<VerificationProgress> _handler;

        public SynchronousProgress(Action<VerificationProgress> handler)
        {
            _handler = handler;
        }

        public void Report(VerificationProgress value)
        {
            _handler(value);
        }
    }
}
