using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using Microsoft.Data.Sqlite;

namespace ParityProof.Engine.Cache;

public sealed class SqliteIndexCache : IIndexCache
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private const double TIMESTAMP_TOLERANCE_SECONDS = 2.0;

    // Earlier versions could store the hash of a file under another path that differs from it only in case. They keep
    // their hashes in the table MediaCache, so one that is opened again after an update cannot add wrong ones here.
    // Use a new name again if the hashes stored so far can no longer be trusted.
    private const string TABLE_NAME = "MediaHashes";

    private volatile bool _initialized;
    private bool _isUsable;

    public SqliteIndexCache(string? dbPath = null)
    {
        if (string.IsNullOrWhiteSpace(dbPath))
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string baseDir = Path.Combine(appData, "ParityProof");
            Directory.CreateDirectory(baseDir);
            dbPath = Path.Combine(baseDir, "cache_index.db");
        }

        SqliteConnectionStringBuilder builder = new()
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 30
        };

        _connectionString = builder.ConnectionString;
    }

    /// <returns>
    /// False if the cache cannot be used, for example because its drive is full or write-protected. It then counts as
    /// empty until the app restarts: hashes are computed again, and a verification does not fail because of it.
    /// </returns>
    private async Task<bool> TryInitializeAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return _isUsable;
        }

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return _isUsable;
            }

            try
            {
                await CreateTableAsync(cancellationToken).ConfigureAwait(false);
                _isUsable = true;
            }
            catch (SqliteException ex)
            {
                AppLogger.Logger.Warning(ex, "The hash cache cannot be used. Files are read again until the app restarts");
            }

            _initialized = true;
            return _isUsable;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private async Task CreateTableAsync(CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 30000;";
        await pragmaCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand tableCmd = connection.CreateCommand();
        tableCmd.CommandText = $@"
            CREATE TABLE IF NOT EXISTS {TABLE_NAME} (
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
            CREATE INDEX IF NOT EXISTS IX_{TABLE_NAME}_Length ON {TABLE_NAME}(FileLength);
            CREATE INDEX IF NOT EXISTS IX_{TABLE_NAME}_Lookup ON {TABLE_NAME}(FilePath, LastWriteTimeUtc, FileLength);
            DROP TABLE IF EXISTS MediaCache;";
        await tableCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<MediaFile?> GetAsync(
        string filePath,
        long fileLength,
        DateTime lastWriteTimeUtc,
        CancellationToken cancellationToken = default)
    {
        if (!await TryInitializeAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $@"
            SELECT RelativePath, Category, HeadHash, TailHash, DeepHash, FullHash, LastWriteTimeUtc
            FROM {TABLE_NAME}
            WHERE FilePath = @path AND FileLength = @length;";

        command.Parameters.AddWithValue("@path", filePath);
        command.Parameters.AddWithValue("@length", fileLength);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            long cachedTicks = reader.GetInt64(6);
            TimeSpan delta = lastWriteTimeUtc - new DateTime(cachedTicks, DateTimeKind.Utc);
            if (Math.Abs(delta.TotalSeconds) <= TIMESTAMP_TOLERANCE_SECONDS)
            {
                string relativePath = reader.GetString(0);
                MediaCategory category = (MediaCategory)reader.GetInt32(1);
                ulong? headHash = reader.IsDBNull(2) ? null : (ulong)reader.GetInt64(2);
                ulong? tailHash = reader.IsDBNull(3) ? null : (ulong)reader.GetInt64(3);
                ulong? deepHash = reader.IsDBNull(4) ? null : (ulong)reader.GetInt64(4);
                ulong? fullHash = reader.IsDBNull(5) ? null : (ulong)reader.GetInt64(5);

                return new MediaFile(
                    RelativePath: relativePath,
                    FullPath: filePath,
                    FileLength: fileLength,
                    LastWriteTimeUtc: lastWriteTimeUtc,
                    Category: category,
                    HeadHash: headHash,
                    TailHash: tailHash,
                    DeepHash: deepHash,
                    FullHash: fullHash);
            }
        }

        return null;
    }

    public async Task<IReadOnlyDictionary<string, MediaFile>> GetBatchAsync(
        IReadOnlyList<MediaFile> files,
        CancellationToken cancellationToken = default)
    {
        Dictionary<string, MediaFile> result = new(StringComparer.Ordinal);
        if (files.Count == 0)
        {
            return result;
        }

        if (!await TryInitializeAsync(cancellationToken).ConfigureAwait(false))
        {
            return result;
        }

        Dictionary<string, MediaFile> inputLookup = new(files.Count, StringComparer.Ordinal);
        foreach (MediaFile file in files)
        {
            inputLookup[file.FullPath] = file;
        }

        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        const int CHUNK_SIZE = 500;
        List<MediaFile> filesList = files as List<MediaFile> ?? files.ToList();

        for (int i = 0; i < filesList.Count; i += CHUNK_SIZE)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int currentBatchCount = Math.Min(CHUNK_SIZE, filesList.Count - i);

            await using SqliteCommand command = connection.CreateCommand();
            List<string> parameterNames = new(currentBatchCount);

            for (int j = 0; j < currentBatchCount; j++)
            {
                string paramName = "@p" + j;
                parameterNames.Add(paramName);
                command.Parameters.AddWithValue(paramName, filesList[i + j].FullPath);
            }

            command.CommandText = $@"
                SELECT FilePath, RelativePath, FileLength, LastWriteTimeUtc, Category, HeadHash, TailHash, DeepHash, FullHash
                FROM {TABLE_NAME}
                WHERE FilePath IN ({string.Join(",", parameterNames)});";

            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                string path = reader.GetString(0);
                if (inputLookup.TryGetValue(path, out MediaFile? candidate))
                {
                    long length = reader.GetInt64(2);
                    long lastWriteTicks = reader.GetInt64(3);

                    TimeSpan delta = candidate.LastWriteTimeUtc - new DateTime(lastWriteTicks, DateTimeKind.Utc);
                    if (candidate.FileLength == length && Math.Abs(delta.TotalSeconds) <= TIMESTAMP_TOLERANCE_SECONDS)
                    {
                        string relativePath = reader.GetString(1);
                        MediaCategory category = (MediaCategory)reader.GetInt32(4);
                        ulong? headHash = reader.IsDBNull(5) ? null : (ulong)reader.GetInt64(5);
                        ulong? tailHash = reader.IsDBNull(6) ? null : (ulong)reader.GetInt64(6);
                        ulong? deepHash = reader.IsDBNull(7) ? null : (ulong)reader.GetInt64(7);
                        ulong? fullHash = reader.IsDBNull(8) ? null : (ulong)reader.GetInt64(8);

                        result[path] = new MediaFile(
                            RelativePath: relativePath,
                            FullPath: path,
                            FileLength: length,
                            LastWriteTimeUtc: candidate.LastWriteTimeUtc,
                            Category: category,
                            HeadHash: headHash,
                            TailHash: tailHash,
                            DeepHash: deepHash,
                            FullHash: fullHash);
                    }
                }
            }
        }

        return result;
    }

    public async Task UpsertBatchAsync(
        IEnumerable<MediaFile> files,
        CancellationToken cancellationToken = default)
    {
        List<MediaFile> fileList = files as List<MediaFile> ?? files.ToList();
        if (fileList.Count == 0)
        {
            return;
        }

        if (!await TryInitializeAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        const int MAX_RETRIES = 3;
        for (int attempt = 1; attempt <= MAX_RETRIES; attempt++)
        {
            try
            {
                await using SqliteConnection connection = new(_connectionString);
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

                await using SqliteTransaction transaction = connection.BeginTransaction();
                await using SqliteCommand command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $@"
                    INSERT INTO {TABLE_NAME} (
                        FilePath, RelativePath, FileLength, LastWriteTimeUtc, Category, HeadHash, TailHash, DeepHash, FullHash
                    ) VALUES (
                        @path, @relPath, @length, @lastWrite, @category, @headHash, @tailHash, @deepHash, @fullHash
                    ) ON CONFLICT(FilePath) DO UPDATE SET
                        RelativePath = excluded.RelativePath,
                        FileLength = excluded.FileLength,
                        LastWriteTimeUtc = excluded.LastWriteTimeUtc,
                        Category = excluded.Category,
                        HeadHash = excluded.HeadHash,
                        TailHash = excluded.TailHash,
                        DeepHash = excluded.DeepHash,
                        FullHash = excluded.FullHash;";

                SqliteParameter pathParam = command.Parameters.Add("@path", SqliteType.Text);
                SqliteParameter relPathParam = command.Parameters.Add("@relPath", SqliteType.Text);
                SqliteParameter lengthParam = command.Parameters.Add("@length", SqliteType.Integer);
                SqliteParameter lastWriteParam = command.Parameters.Add("@lastWrite", SqliteType.Integer);
                SqliteParameter categoryParam = command.Parameters.Add("@category", SqliteType.Integer);
                SqliteParameter headHashParam = command.Parameters.Add("@headHash", SqliteType.Integer);
                SqliteParameter tailHashParam = command.Parameters.Add("@tailHash", SqliteType.Integer);
                SqliteParameter deepHashParam = command.Parameters.Add("@deepHash", SqliteType.Integer);
                SqliteParameter fullHashParam = command.Parameters.Add("@fullHash", SqliteType.Integer);

                foreach (MediaFile file in fileList)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    pathParam.Value = file.FullPath;
                    relPathParam.Value = file.RelativePath;
                    lengthParam.Value = file.FileLength;
                    lastWriteParam.Value = file.LastWriteTimeUtc.Ticks;
                    categoryParam.Value = (int)file.Category;
                    headHashParam.Value = file.HeadHash.HasValue ? (long)file.HeadHash.Value : DBNull.Value;
                    tailHashParam.Value = file.TailHash.HasValue ? (long)file.TailHash.Value : DBNull.Value;
                    deepHashParam.Value = file.DeepHash.HasValue ? (long)file.DeepHash.Value : DBNull.Value;
                    fullHashParam.Value = file.FullHash.HasValue ? (long)file.FullHash.Value : DBNull.Value;

                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 && attempt < MAX_RETRIES)
            {
                int delayMs = 50 * (int)Math.Pow(3, attempt - 1);
                AppLogger.Logger.Warning(
                    ex,
                    "SQLite lock contention on UpsertBatchAsync attempt {Attempt}. Retrying in {DelayMs} ms",
                    attempt,
                    delayMs);
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task<IReadOnlyList<MediaFile>> GetByLengthAsync(
        long fileLength,
        CancellationToken cancellationToken = default)
    {
        if (!await TryInitializeAsync(cancellationToken).ConfigureAwait(false))
        {
            return Array.Empty<MediaFile>();
        }

        List<MediaFile> list = new();
        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $@"
            SELECT FilePath, RelativePath, LastWriteTimeUtc, Category, HeadHash, TailHash, DeepHash, FullHash
            FROM {TABLE_NAME}
            WHERE FileLength = @length;";
        command.Parameters.AddWithValue("@length", fileLength);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            string filePath = reader.GetString(0);
            string relativePath = reader.GetString(1);
            long lastWriteTicks = reader.GetInt64(2);
            MediaCategory category = (MediaCategory)reader.GetInt32(3);
            ulong? headHash = reader.IsDBNull(4) ? null : (ulong)reader.GetInt64(4);
            ulong? tailHash = reader.IsDBNull(5) ? null : (ulong)reader.GetInt64(5);
            ulong? deepHash = reader.IsDBNull(6) ? null : (ulong)reader.GetInt64(6);
            ulong? fullHash = reader.IsDBNull(7) ? null : (ulong)reader.GetInt64(7);

            list.Add(new MediaFile(
                RelativePath: relativePath,
                FullPath: filePath,
                FileLength: fileLength,
                LastWriteTimeUtc: new DateTime(lastWriteTicks, DateTimeKind.Utc),
                Category: category,
                HeadHash: headHash,
                TailHash: tailHash,
                DeepHash: deepHash,
                FullHash: fullHash));
        }

        return list;
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        if (!await TryInitializeAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await using SqliteConnection connection = new(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM {TABLE_NAME};";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        _semaphore.Dispose();
        return ValueTask.CompletedTask;
    }
}
