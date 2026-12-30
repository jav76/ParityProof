using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Cache;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class SqliteIndexCacheTests : IAsyncDisposable
{
    private readonly string _dbPath;
    private readonly SqliteIndexCache _cache;

    public SqliteIndexCacheTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), "ParityProof_CacheTest_" + Guid.NewGuid().ToString("N") + ".db");
        _cache = new SqliteIndexCache(_dbPath);
    }

    [Fact]
    public async Task UpsertAndGet_PersistsAndRetrievesCachedFile()
    {
        DateTime now = DateTime.UtcNow;
        MediaFile file = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/media/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 45_000_000,
            LastWriteTimeUtc: now,
            Category: MediaCategory.PhotoRaw,
            HeadHash: 123456789UL,
            TailHash: 987654321UL,
            DeepHash: 777777777UL,
            FullHash: 555555555UL);

        await _cache.UpsertBatchAsync(new[] { file });

        MediaFile? retrieved = await _cache.GetAsync(file.FullPath, file.FileLength, now);

        Assert.NotNull(retrieved);
        Assert.Equal(file.FullPath, retrieved.FullPath);
        Assert.Equal(file.FileLength, retrieved.FileLength);
        Assert.Equal(file.HeadHash, retrieved.HeadHash);
        Assert.Equal(file.TailHash, retrieved.TailHash);
        Assert.Equal(file.DeepHash, retrieved.DeepHash);
        Assert.Equal(file.FullHash, retrieved.FullHash);

        IReadOnlyList<MediaFile> byLength = await _cache.GetByLengthAsync(file.FileLength);
        Assert.Single(byLength);
        Assert.Equal(file.FullPath, byLength[0].FullPath);
        Assert.Equal(file.DeepHash, byLength[0].DeepHash);
    }

    [Fact]
    public async Task GetBatchAsync_ResolvesCachedHashesInBulk()
    {
        DateTime now = DateTime.UtcNow;
        List<MediaFile> toInsert = new();
        for (int i = 0; i < 50; i++)
        {
            toInsert.Add(new MediaFile(
                RelativePath: $"photo_{i}.jpg",
                FullPath: $"/storage/dest/photo_{i}.jpg",
                FileLength: 1000 + i,
                LastWriteTimeUtc: now,
                Category: MediaCategory.PhotoStandard,
                HeadHash: (ulong)(100 + i),
                TailHash: (ulong)(200 + i),
                DeepHash: (ulong)(250 + i),
                FullHash: (ulong)(300 + i)));
        }

        await _cache.UpsertBatchAsync(toInsert);

        List<MediaFile> queryFiles = new(toInsert);
        queryFiles.Add(new MediaFile(
            RelativePath: "not_cached.jpg",
            FullPath: "/storage/dest/not_cached.jpg",
            FileLength: 9999,
            LastWriteTimeUtc: now,
            Category: MediaCategory.PhotoStandard));

        IReadOnlyDictionary<string, MediaFile> batchResult = await _cache.GetBatchAsync(queryFiles);

        Assert.Equal(50, batchResult.Count);
        Assert.False(batchResult.ContainsKey("/storage/dest/not_cached.jpg"));

        for (int i = 0; i < 50; i++)
        {
            string path = $"/storage/dest/photo_{i}.jpg";
            Assert.True(batchResult.TryGetValue(path, out MediaFile? cached));
            Assert.NotNull(cached);
            Assert.Equal((ulong)(100 + i), cached.HeadHash);
            Assert.Equal((ulong)(200 + i), cached.TailHash);
            Assert.Equal((ulong)(250 + i), cached.DeepHash);
            Assert.Equal((ulong)(300 + i), cached.FullHash);
        }
    }

    [Fact]
    public async Task GetBatchAsync_HandlesLargeBatchAcrossChunkBoundaries()
    {
        DateTime now = DateTime.UtcNow;
        List<MediaFile> largeBatch = new();
        for (int i = 0; i < 600; i++)
        {
            largeBatch.Add(new MediaFile(
                RelativePath: $"img_{i}.cr3",
                FullPath: $"/media/card/img_{i}.cr3",
                FileLength: 5000 + i,
                LastWriteTimeUtc: now,
                Category: MediaCategory.PhotoRaw,
                HeadHash: (ulong)(1000 + i),
                TailHash: (ulong)(2000 + i),
                DeepHash: (ulong)(2500 + i),
                FullHash: (ulong)(3000 + i)));
        }

        await _cache.UpsertBatchAsync(largeBatch);

        IReadOnlyDictionary<string, MediaFile> results = await _cache.GetBatchAsync(largeBatch);
        Assert.Equal(600, results.Count);
    }

    [Fact]
    public async Task GetBatchAsync_KeepsPathsThatDifferOnlyInCaseApart()
    {
        MediaFile upper = CreateHashedFile("/media/ssd/Trip/IMG_0001.JPG", fullHash: 1);
        MediaFile lower = CreateHashedFile("/media/ssd/trip/img_0001.jpg", fullHash: 2);
        await _cache.UpsertBatchAsync([upper, lower]);

        IReadOnlyDictionary<string, MediaFile> cached = await _cache.GetBatchAsync([upper, lower]);

        Assert.Equal(1UL, cached[upper.FullPath].FullHash);
        Assert.Equal(2UL, cached[lower.FullPath].FullHash);
    }

    // Compared with the wrong row, a changed file looks unchanged and gets its old hash.
    [Fact]
    public async Task GetBatchAsync_ChangedFile_DoesNotGetItsOldHashThroughACaseVariant()
    {
        MediaFile upper = CreateHashedFile("/media/card/IMG_0001.JPG", fullHash: 1);
        MediaFile lower = CreateHashedFile("/media/card/img_0001.jpg", fullHash: 2);
        await _cache.UpsertBatchAsync([upper]);

        Assert.Empty(await _cache.GetBatchAsync(
            [upper with { LastWriteTimeUtc = upper.LastWriteTimeUtc.AddHours(1) }, lower]));
    }

    // An earlier version can be opened again at any time, so its hashes may also appear after the update.
    [Fact]
    public async Task HashesFromAnEarlierVersion_AreNeverUsed()
    {
        MediaFile file = CreateHashedFile("/media/card/IMG_0001.JPG", fullHash: 1);
        MediaFile otherFile = CreateHashedFile("/media/card/IMG_0002.JPG", fullHash: 2);
        await StoreWithEarlierVersionAsync(file);

        SqliteIndexCache updated = new(_dbPath);
        Assert.Null(await updated.GetAsync(file.FullPath, file.FileLength, file.LastWriteTimeUtc));
        await updated.UpsertBatchAsync([otherFile]);

        await StoreWithEarlierVersionAsync(file);
        await StoreWithEarlierVersionAsync(otherFile with { FullHash = 1 });

        foreach (SqliteIndexCache cache in new[] { updated, new SqliteIndexCache(_dbPath) })
        {
            IReadOnlyDictionary<string, MediaFile> cached = await cache.GetBatchAsync([file, otherFile]);
            Assert.Equal(2UL, Assert.Single(cached).Value.FullHash);
        }
    }

    [Fact]
    public async Task UnusableCacheFile_CountsAsEmpty()
    {
        await File.WriteAllTextAsync(_dbPath, string.Concat(Enumerable.Repeat("This is not a database. ", 100)));
        MediaFile file = CreateHashedFile("/media/card/IMG_0001.JPG", fullHash: 1);

        await _cache.UpsertBatchAsync([file]);

        Assert.Null(await _cache.GetAsync(file.FullPath, file.FileLength, file.LastWriteTimeUtc));
        Assert.Empty(await _cache.GetBatchAsync([file]));
        Assert.Empty(await _cache.GetByLengthAsync(file.FileLength));
    }

    [Fact]
    public async Task OpeningTheCache_DoesNotWaitForAnotherWriter()
    {
        MediaFile file = CreateHashedFile("/media/card/IMG_0001.JPG", fullHash: 1);
        await _cache.UpsertBatchAsync([file]);
        await using SqliteConnection writer = new($"Data Source={_dbPath}");
        await writer.OpenAsync();
        await using SqliteTransaction transaction = writer.BeginTransaction();

        SqliteIndexCache secondWindow = new(_dbPath);
        MediaFile? cached = await Task
            .Run(() => secondWindow.GetAsync(file.FullPath, file.FileLength, file.LastWriteTimeUtc))
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(cached);
    }

    [Fact]
    public async Task UpsertBatchAsync_HandlesConcurrentWritesGracefully()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), "ParityProof_ConcurrentTest_" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            List<Task> concurrentUpsertTasks = new();
            const int TASK_COUNT = 5;
            const int FILES_PER_TASK = 20;

            for (int t = 0; t < TASK_COUNT; t++)
            {
                int taskId = t;
                concurrentUpsertTasks.Add(Task.Run(async () =>
                {
                    await using SqliteIndexCache localCache = new(dbPath);
                    List<MediaFile> files = new();
                    for (int f = 0; f < FILES_PER_TASK; f++)
                    {
                        files.Add(new MediaFile(
                            RelativePath: $"task_{taskId}/file_{f}.jpg",
                            FullPath: $"/media/task_{taskId}/file_{f}.jpg",
                            FileLength: 1000 + f,
                            LastWriteTimeUtc: new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                            Category: MediaCategory.PhotoStandard,
                            HeadHash: (ulong)(taskId * 100 + f)));
                    }

                    await localCache.UpsertBatchAsync(files);
                }));
            }

            await Task.WhenAll(concurrentUpsertTasks);

            await using SqliteIndexCache verifyCache = new(dbPath);
            for (int t = 0; t < TASK_COUNT; t++)
            {
                for (int f = 0; f < FILES_PER_TASK; f++)
                {
                    MediaFile? retrieved = await verifyCache.GetAsync(
                        $"/media/task_{t}/file_{f}.jpg",
                        1000 + f,
                        new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                    Assert.NotNull(retrieved);
                    Assert.Equal((ulong)(t * 100 + f), retrieved.HeadHash);
                }
            }
        }
        finally
        {
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
        }
    }

    [Fact]
    public async Task GetAsync_TimestampWithinTolerance_ReturnsCacheHit()
    {
        DateTime baseTime = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        MediaFile file = new(
            RelativePath: "DCIM/IMG_9999.JPG",
            FullPath: "/media/card/DCIM/IMG_9999.JPG",
            FileLength: 5_000_000,
            LastWriteTimeUtc: baseTime,
            Category: MediaCategory.PhotoStandard,
            HeadHash: 111111UL,
            TailHash: 222222UL,
            DeepHash: 333333UL,
            FullHash: 444444UL);

        await _cache.UpsertBatchAsync(new[] { file });

        // Sub-second filesystem resolution differences (e.g. exFAT 10ms vs ext4 1ns)
        MediaFile? hit500ms = await _cache.GetAsync(file.FullPath, file.FileLength, baseTime.AddMilliseconds(500));
        Assert.NotNull(hit500ms);
        Assert.Equal(file.HeadHash, hit500ms.HeadHash);

        // FAT32 2-second timestamp resolution difference
        MediaFile? hit1800ms = await _cache.GetAsync(file.FullPath, file.FileLength, baseTime.AddSeconds(1.8));
        Assert.NotNull(hit1800ms);
        Assert.Equal(file.HeadHash, hit1800ms.HeadHash);

        // Modified file (outside 2.0s tolerance window)
        MediaFile? miss3s = await _cache.GetAsync(file.FullPath, file.FileLength, baseTime.AddSeconds(3.5));
        Assert.Null(miss3s);
    }

    [Fact]
    public async Task GetBatchAsync_TimestampWithinTolerance_ReturnsCacheHit()
    {
        DateTime baseTime = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        MediaFile file = new(
            RelativePath: "DCIM/IMG_8888.JPG",
            FullPath: "/media/card/DCIM/IMG_8888.JPG",
            FileLength: 2_500_000,
            LastWriteTimeUtc: baseTime,
            Category: MediaCategory.PhotoStandard,
            HeadHash: 555555UL,
            TailHash: 666666UL,
            DeepHash: 777777UL,
            FullHash: 888888UL);

        await _cache.UpsertBatchAsync(new[] { file });

        MediaFile queryWithinTolerance = file with { LastWriteTimeUtc = baseTime.AddSeconds(1.2) };
        IReadOnlyDictionary<string, MediaFile> hitBatch = await _cache.GetBatchAsync(new[] { queryWithinTolerance });
        Assert.Single(hitBatch);
        Assert.Equal(file.HeadHash, hitBatch[file.FullPath].HeadHash);

        MediaFile queryOutsideTolerance = file with { LastWriteTimeUtc = baseTime.AddSeconds(4.0) };
        IReadOnlyDictionary<string, MediaFile> missBatch = await _cache.GetBatchAsync(new[] { queryOutsideTolerance });
        Assert.Empty(missBatch);
    }

    private async Task StoreWithEarlierVersionAsync(MediaFile file)
    {
        await using SqliteConnection connection = new($"Data Source={_dbPath}");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS MediaCache (
                FilePath TEXT PRIMARY KEY,
                RelativePath TEXT NOT NULL,
                FileLength INTEGER NOT NULL,
                LastWriteTimeUtc INTEGER NOT NULL,
                Category INTEGER NOT NULL,
                HeadHash INTEGER,
                TailHash INTEGER,
                DeepHash INTEGER,
                FullHash INTEGER
            );
            CREATE INDEX IF NOT EXISTS IX_MediaCache_Length ON MediaCache(FileLength);
            CREATE INDEX IF NOT EXISTS IX_MediaCache_Lookup ON MediaCache(FilePath, LastWriteTimeUtc, FileLength);
            INSERT INTO MediaCache VALUES (@path, @relativePath, @length, @lastWrite, 0, NULL, NULL, NULL, @fullHash);";
        command.Parameters.AddWithValue("@path", file.FullPath);
        command.Parameters.AddWithValue("@relativePath", file.RelativePath);
        command.Parameters.AddWithValue("@length", file.FileLength);
        command.Parameters.AddWithValue("@lastWrite", file.LastWriteTimeUtc.Ticks);
        command.Parameters.AddWithValue("@fullHash", (long)file.FullHash!.Value);
        await command.ExecuteNonQueryAsync();
    }

    private static MediaFile CreateHashedFile(string path, ulong fullHash) => new(
        RelativePath: Path.GetFileName(path),
        FullPath: path,
        FileLength: 1000,
        LastWriteTimeUtc: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        Category: MediaCategory.PhotoStandard,
        FullHash: fullHash);

    public async ValueTask DisposeAsync()
    {
        await _cache.DisposeAsync();
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch
        {
            // Ignore file deletion error during test cleanup
        }
    }
}
