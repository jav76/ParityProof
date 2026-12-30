using System;
using System.Collections.Generic;
using System.Diagnostics;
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

public sealed class HashPersistenceTimingTests : IDisposable
{
    private readonly string _testDir;
    private readonly string _cardDir;
    private readonly string _backupDir;
    private readonly SqliteIndexCache _cache;

    public HashPersistenceTimingTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "ParityProof_PersistTests_" + Guid.NewGuid().ToString("N"));
        _cardDir = Path.Combine(_testDir, "card");
        _backupDir = Path.Combine(_testDir, "backup");
        Directory.CreateDirectory(_cardDir);
        Directory.CreateDirectory(_backupDir);
        _cache = new SqliteIndexCache(Path.Combine(_testDir, "cache.db"));
    }

    [Fact]
    public async Task VerifyAsync_MoreHashesThanOneBatch_SavesThemAllWithoutWaitingBetweenBatches()
    {
        const int FULL_BATCHES = 6;
        const int FILE_COUNT = MultiDestinationVerifier.PERSISTENCE_BATCH_CAPACITY * FULL_BATCHES / 2;
        CreateBackedUpFiles(FILE_COUNT);

        Stopwatch stopwatch = Stopwatch.StartNew();
        IReadOnlyList<VerificationResultItem> results = await VerifyAsync();
        stopwatch.Stop();

        Assert.Equal(FILE_COUNT, results.Count);
        Assert.All(results, AssertVerified);

        IReadOnlyDictionary<string, MediaFile> saved = await _cache.GetBatchAsync(
            results.Select(result => result.SourceFile).ToList());
        Assert.Equal(FILE_COUNT, saved.Count);
        Assert.All(saved.Values, file => Assert.NotNull(file.HeadHash));

        AssertFasterThanIntervals(stopwatch.Elapsed, FULL_BATCHES / 2);
    }

    [Fact]
    public async Task VerifyAsync_FewFiles_DoesNotWaitForTheNextFlushInterval()
    {
        const int RUNS = 5;
        CreateBackedUpFiles(3);

        Stopwatch stopwatch = Stopwatch.StartNew();
        for (int run = 0; run < RUNS; run++)
        {
            Assert.All(await VerifyAsync(), AssertVerified);
        }

        AssertFasterThanIntervals(stopwatch.Elapsed, RUNS / 2);
    }

    private void CreateBackedUpFiles(int count)
    {
        for (int i = 0; i < count; i++)
        {
            byte[] content = new byte[100 + i];
            Random.Shared.NextBytes(content);
            File.WriteAllBytes(Path.Combine(_cardDir, $"IMG_{i:D5}.JPG"), content);
            File.WriteAllBytes(Path.Combine(_backupDir, $"IMG_{i:D5}.JPG"), content);
        }
    }

    private async Task<IReadOnlyList<VerificationResultItem>> VerifyAsync()
    {
        MultiDestinationVerifier verifier = new(_cache);
        (_, IReadOnlyList<VerificationResultItem> results) = await verifier.VerifyAsync(
            _cardDir,
            new[] { new BackupDestination("ssd", "SSD", _backupDir) },
            VerificationMode.Quick,
            FilterPreset.PhotosOnly);
        return results;
    }

    private static void AssertVerified(VerificationResultItem result) =>
        Assert.Equal(MediaStatus.Verified, result.DestinationStatuses["ssd"].Status);

    private static void AssertFasterThanIntervals(TimeSpan elapsed, int intervals)
    {
        TimeSpan limit = TimeSpan.FromMilliseconds(MultiDestinationVerifier.PERSISTENCE_FLUSH_INTERVAL_MS * intervals);
        Assert.True(elapsed < limit, $"Verification took {elapsed}, expected less than {limit}.");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_testDir, recursive: true);
    }
}
