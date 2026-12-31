using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;

namespace ParityProof.Engine.Matching;

public sealed class ContentAddressedMatcher
{
    internal const string NO_MATCHING_SIZE_REASON = "No file found with matching byte size.";

    private readonly IIndexCache? _cache;

    public ContentAddressedMatcher(IIndexCache? cache = null)
    {
        _cache = cache;
    }

    public async Task<MediaFile> EnsureHashesAsync(
        MediaFile file,
        VerificationMode mode,
        ConcurrentDictionary<string, MediaFile>? inMemoryCache = null,
        ChannelWriter<MediaFile>? persistenceWriter = null,
        Action<long>? onBytesRead = null,
        CancellationToken cancellationToken = default)
    {
        MediaFile updated = file;

        if (inMemoryCache is not null && inMemoryCache.TryGetValue(file.FullPath, out MediaFile? memCached))
        {
            if (mode == VerificationMode.Quick && memCached.HeadHash.HasValue && memCached.TailHash.HasValue)
            {
                return memCached;
            }

            if (mode == VerificationMode.Deep && memCached.DeepHash.HasValue)
            {
                return memCached;
            }

            if (mode == VerificationMode.Full && memCached.FullHash.HasValue)
            {
                return memCached;
            }

            updated = memCached;
        }
        else if (_cache is not null)
        {
            MediaFile? cached = await _cache.GetAsync(
                file.FullPath,
                file.FileLength,
                file.LastWriteTimeUtc,
                cancellationToken).ConfigureAwait(false);

            if (cached is not null)
            {
                inMemoryCache?.TryAdd(cached.FullPath, cached);

                if (mode == VerificationMode.Quick && cached.HeadHash.HasValue && cached.TailHash.HasValue)
                {
                    return cached;
                }

                if (mode == VerificationMode.Deep && cached.DeepHash.HasValue)
                {
                    return cached;
                }

                if (mode == VerificationMode.Full && cached.FullHash.HasValue)
                {
                    return cached;
                }

                updated = cached;
            }
        }

        if (mode == VerificationMode.Quick)
        {
            if (!updated.HeadHash.HasValue || !updated.TailHash.HasValue)
            {
                (ulong head, ulong tail) = ChunkReader.ComputeHeadTailHash(file.FullPath);
                ScannedFile.ThrowIfSizeChanged(file);
                updated = updated with { HeadHash = head, TailHash = tail };
                onBytesRead?.Invoke(ChunkReader.DEFAULT_CHUNK_SIZE * 2);

                if (inMemoryCache is not null)
                {
                    inMemoryCache[updated.FullPath] = updated;
                }

                if (persistenceWriter is not null)
                {
                    persistenceWriter.TryWrite(updated);
                }
                else if (_cache is not null)
                {
                    await _cache.UpsertBatchAsync(new[] { updated }, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        else if (mode == VerificationMode.Deep)
        {
            if (!updated.DeepHash.HasValue)
            {
                ulong deepHash = DeepProbeHasher.ComputeDeepHash(
                    file.FullPath,
                    onBytesRead: onBytesRead,
                    cancellationToken: cancellationToken);
                ScannedFile.ThrowIfSizeChanged(file);

                updated = updated with { DeepHash = deepHash };

                if (inMemoryCache is not null)
                {
                    inMemoryCache[updated.FullPath] = updated;
                }

                if (persistenceWriter is not null)
                {
                    persistenceWriter.TryWrite(updated);
                }
                else if (_cache is not null)
                {
                    await _cache.UpsertBatchAsync(new[] { updated }, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        else if (mode == VerificationMode.Full)
        {
            if (!updated.FullHash.HasValue)
            {
                FileHashResult hashResult = await AsyncDoubleBufferedFileHasher.ComputeHashAsync(
                    file.FullPath,
                    onBytesRead: onBytesRead,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                ScannedFile.ThrowIfSizeChanged(file);

                updated = updated with
                {
                    FullHash = hashResult.FullHash,
                    HeadHash = updated.HeadHash ?? hashResult.HeadHash
                };

                if (inMemoryCache is not null)
                {
                    inMemoryCache[updated.FullPath] = updated;
                }

                if (persistenceWriter is not null)
                {
                    persistenceWriter.TryWrite(updated);
                }
                else if (_cache is not null)
                {
                    await _cache.UpsertBatchAsync(new[] { updated }, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return updated;
    }

    /// <summary>
    /// Matches the whole card by file name and size, without reading any file. The results follow the order of
    /// <paramref name="sourceFiles"/>. Two different photos can share a name and size (a restarted camera counter,
    /// uncompressed RAW), so each backup file counts for at most one card file. If the backup has too few of them and
    /// the folders do not tell which photo it holds, all of these photos are missing: a guess could hide the one that
    /// was never backed up.
    /// </summary>
    internal static IReadOnlyList<FileMatchStatus> MatchByNameAndSize(
        IReadOnlyList<MediaFile> sourceFiles,
        BackupDestination destination,
        IReadOnlyList<MediaFile> destinationFiles)
    {
        Dictionary<(long Length, string Name), List<MediaFile>> unclaimed = destinationFiles
            .GroupBy(NameAndSizeOf)
            .ToDictionary(group => group.Key, group => group.ToList());
        MediaFile?[] matches = sourceFiles.Select(file => ClaimSamePath(file, StringComparison.Ordinal)).ToArray();
        for (int i = 0; i < matches.Length; i++)
        {
            matches[i] ??= ClaimSamePath(sourceFiles[i], StringComparison.OrdinalIgnoreCase);
        }

        foreach (IGrouping<(long Length, string Name), int> group in Enumerable.Range(0, sourceFiles.Count)
            .Where(index => matches[index] is null)
            .GroupBy(index => NameAndSizeOf(sourceFiles[index])))
        {
            List<int> unmatched = group.ToList();
            if (!unclaimed.TryGetValue(group.Key, out List<MediaFile>? candidates) || candidates.Count < unmatched.Count)
            {
                continue;
            }

            for (int i = 0; i < unmatched.Count; i++)
            {
                matches[unmatched[i]] = candidates[i];
            }
        }

        HashSet<long> backedUpSizes = destinationFiles.Select(file => file.FileLength).ToHashSet();
        return sourceFiles.Select((sourceFile, index) => new FileMatchStatus(
            DestinationId: destination.Id,
            DestinationRootPath: destination.RootPath,
            Status: matches[index] is not null ? MediaStatus.Verified : MediaStatus.Missing,
            MatchedFilePath: matches[index]?.FullPath,
            FailureReason: matches[index] is not null ? null : DescribeMissing(sourceFile))).ToArray();

        MediaFile? ClaimSamePath(MediaFile sourceFile, StringComparison comparison)
        {
            if (!unclaimed.TryGetValue(NameAndSizeOf(sourceFile), out List<MediaFile>? candidates))
            {
                return null;
            }

            int index = candidates.FindIndex(candidate => string.Equals(
                candidate.RelativePath,
                sourceFile.RelativePath,
                comparison));
            if (index < 0)
            {
                return null;
            }

            MediaFile match = candidates[index];
            candidates.RemoveAt(index);
            return match;
        }

        string DescribeMissing(MediaFile sourceFile)
        {
            if (!backedUpSizes.Contains(sourceFile.FileLength))
            {
                return NO_MATCHING_SIZE_REASON;
            }

            return unclaimed.ContainsKey(NameAndSizeOf(sourceFile))
                ? "The backup has fewer files with this name and size than the card. Quick mode can tell which are missing."
                : "The backup has files of this size, but none with this name. Quick mode can find renamed copies.";
        }
    }

    public async Task<FileMatchStatus> MatchFileAsync(
        MediaFile sourceFile,
        BackupDestination destination,
        Dictionary<long, List<MediaFile>> destinationIndexByLength,
        VerificationMode mode,
        ConcurrentDictionary<string, MediaFile>? inMemoryCache = null,
        ChannelWriter<MediaFile>? persistenceWriter = null,
        Action<long>? onSourceBytesRead = null,
        Action<long>? onDestBytesRead = null,
        CancellationToken cancellationToken = default,
        ConcurrentDictionary<string, ExceptionDispatchInfo>? unreadableFiles = null)
    {
        if (mode == VerificationMode.SuperFast)
        {
            throw new ArgumentException(
                $"Super-Fast matches the whole card at once. Use {nameof(MatchByNameAndSize)}.",
                nameof(mode));
        }

        inMemoryCache ??= new ConcurrentDictionary<string, MediaFile>(StringComparer.Ordinal);
        ExceptionDispatchInfo? readError = null;

        if (!destinationIndexByLength.TryGetValue(sourceFile.FileLength, out List<MediaFile>? candidates) ||
            candidates.Count == 0)
        {
            return new FileMatchStatus(
                DestinationId: destination.Id,
                DestinationRootPath: destination.RootPath,
                Status: MediaStatus.Missing,
                FailureReason: NO_MATCHING_SIZE_REASON);
        }

        string sourceFileName = Path.GetFileName(sourceFile.FullPath);

        if (mode == VerificationMode.Quick)
        {
            MediaFile hydratedSource = await EnsureHashesAsync(
                sourceFile,
                VerificationMode.Quick,
                inMemoryCache,
                persistenceWriter,
                onSourceBytesRead,
                cancellationToken).ConfigureAwait(false);

            List<MediaFile> orderedCandidates = OrderByPathAffinity(candidates, sourceFile.RelativePath, sourceFileName);

            foreach (MediaFile candidate in orderedCandidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                MediaFile? hydratedCandidate = await TryHashCandidateAsync(candidate, VerificationMode.Quick).ConfigureAwait(false);
                if (hydratedCandidate is null)
                {
                    continue;
                }

                if (hydratedSource.HeadHash == hydratedCandidate.HeadHash &&
                    hydratedSource.TailHash == hydratedCandidate.TailHash)
                {
                    return new FileMatchStatus(
                        DestinationId: destination.Id,
                        DestinationRootPath: destination.RootPath,
                        Status: MediaStatus.Verified,
                        MatchedFilePath: hydratedCandidate.FullPath,
                        DestinationHeadHash: hydratedCandidate.HeadHash,
                        DestinationTailHash: hydratedCandidate.TailHash);
                }
            }

            readError?.Throw();

            MediaFile? samePathCandidate = FindSamePath(candidates, sourceFile.RelativePath);

            if (inMemoryCache is not null && samePathCandidate is not null &&
                inMemoryCache.TryGetValue(samePathCandidate.FullPath, out MediaFile? cachedSamePathQuick))
            {
                samePathCandidate = cachedSamePathQuick;
            }

            return new FileMatchStatus(
                DestinationId: destination.Id,
                DestinationRootPath: destination.RootPath,
                Status: samePathCandidate is not null ? MediaStatus.Corrupt : MediaStatus.Missing,
                MatchedFilePath: samePathCandidate?.FullPath,
                FailureReason: samePathCandidate is not null
                    ? "Checksum mismatch on head/tail chunks."
                    : "No candidate matched head/tail checksum.",
                DestinationHeadHash: samePathCandidate?.HeadHash,
                DestinationTailHash: samePathCandidate?.TailHash);
        }

        if (mode == VerificationMode.Deep)
        {
            MediaFile hydratedSource = await EnsureHashesAsync(
                sourceFile,
                VerificationMode.Deep,
                inMemoryCache,
                persistenceWriter,
                onSourceBytesRead,
                cancellationToken).ConfigureAwait(false);

            List<MediaFile> orderedCandidates = OrderByPathAffinity(candidates, sourceFile.RelativePath, sourceFileName);

            foreach (MediaFile candidate in orderedCandidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                MediaFile? hydratedCandidate = await TryHashCandidateAsync(candidate, VerificationMode.Deep).ConfigureAwait(false);
                if (hydratedCandidate is null)
                {
                    continue;
                }

                if (hydratedSource.DeepHash == hydratedCandidate.DeepHash)
                {
                    return new FileMatchStatus(
                        DestinationId: destination.Id,
                        DestinationRootPath: destination.RootPath,
                        Status: MediaStatus.Verified,
                        MatchedFilePath: hydratedCandidate.FullPath,
                        DestinationHeadHash: hydratedCandidate.HeadHash,
                        DestinationTailHash: hydratedCandidate.TailHash,
                        DestinationDeepHash: hydratedCandidate.DeepHash);
                }
            }

            readError?.Throw();

            MediaFile? samePathCandidate = FindSamePath(candidates, sourceFile.RelativePath);

            if (inMemoryCache is not null && samePathCandidate is not null &&
                inMemoryCache.TryGetValue(samePathCandidate.FullPath, out MediaFile? cachedSamePathDeep))
            {
                samePathCandidate = cachedSamePathDeep;
            }

            return new FileMatchStatus(
                DestinationId: destination.Id,
                DestinationRootPath: destination.RootPath,
                Status: samePathCandidate is not null ? MediaStatus.Corrupt : MediaStatus.Missing,
                MatchedFilePath: samePathCandidate?.FullPath,
                FailureReason: samePathCandidate is not null
                    ? "Probe checksum mismatch across interior and boundary slices."
                    : "No candidate matched deep probe checksum.",
                DestinationHeadHash: samePathCandidate?.HeadHash,
                DestinationTailHash: samePathCandidate?.TailHash,
                DestinationDeepHash: samePathCandidate?.DeepHash);
        }

        if (mode == VerificationMode.Full)
        {
            List<MediaFile> orderedCandidates = OrderByPathAffinity(candidates, sourceFile.RelativePath, sourceFileName);

            bool isCleanPathMatch = orderedCandidates.Count == 1 &&
                string.Equals(orderedCandidates[0].RelativePath, sourceFile.RelativePath, StringComparison.OrdinalIgnoreCase);

            if (isCleanPathMatch)
            {
                // Direct full stream with in-flight 64 KB head abort for clean 1:1 match
                MediaFile hydratedSource = await EnsureHashesAsync(
                    sourceFile,
                    VerificationMode.Full,
                    inMemoryCache,
                    persistenceWriter,
                    onSourceBytesRead,
                    cancellationToken).ConfigureAwait(false);

                MediaFile candidate = orderedCandidates[0];
                MediaFile hydratedCandidate;

                if (candidate.FullHash.HasValue)
                {
                    hydratedCandidate = candidate;
                }
                else
                {
                    FileHashResult candHash = await AsyncDoubleBufferedFileHasher.ComputeHashAsync(
                        candidate.FullPath,
                        expectedHeadHash: hydratedSource.HeadHash,
                        onBytesRead: onDestBytesRead,
                        cancellationToken: cancellationToken).ConfigureAwait(false);

                    if (candHash.AbortedEarly || !candHash.Success)
                    {
                        return new FileMatchStatus(
                            DestinationId: destination.Id,
                            DestinationRootPath: destination.RootPath,
                            Status: MediaStatus.Corrupt,
                            MatchedFilePath: candidate.FullPath,
                            FailureReason: "Full file checksum mismatch detected in initial stream chunk.",
                            DestinationHeadHash: candHash.HeadHash,
                            DestinationFullHash: candHash.FullHash);
                    }

                    ScannedFile.ThrowIfSizeChanged(candidate);

                    hydratedCandidate = candidate with
                    {
                        FullHash = candHash.FullHash,
                        HeadHash = candidate.HeadHash ?? candHash.HeadHash
                    };

                    if (inMemoryCache is not null)
                    {
                        inMemoryCache[hydratedCandidate.FullPath] = hydratedCandidate;
                    }

                    if (persistenceWriter is not null)
                    {
                        persistenceWriter.TryWrite(hydratedCandidate);
                    }
                    else if (_cache is not null)
                    {
                        await _cache.UpsertBatchAsync(new[] { hydratedCandidate }, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (hydratedSource.FullHash == hydratedCandidate.FullHash)
                {
                    return new FileMatchStatus(
                        DestinationId: destination.Id,
                        DestinationRootPath: destination.RootPath,
                        Status: MediaStatus.Verified,
                        MatchedFilePath: hydratedCandidate.FullPath,
                        DestinationHeadHash: hydratedCandidate.HeadHash,
                        DestinationTailHash: hydratedCandidate.TailHash,
                        DestinationDeepHash: hydratedCandidate.DeepHash,
                        DestinationFullHash: hydratedCandidate.FullHash);
                }

                return new FileMatchStatus(
                    DestinationId: destination.Id,
                    DestinationRootPath: destination.RootPath,
                    Status: MediaStatus.Corrupt,
                    MatchedFilePath: hydratedCandidate.FullPath,
                    FailureReason: "Full file bit-for-bit checksum mismatch.",
                    DestinationHeadHash: hydratedCandidate.HeadHash,
                    DestinationTailHash: hydratedCandidate.TailHash,
                    DestinationDeepHash: hydratedCandidate.DeepHash,
                    DestinationFullHash: hydratedCandidate.FullHash);
            }
            else
            {
                // Ambiguous or multiple candidates: run 128 KB Quick pass first to prune false candidates
                MediaFile quickSource = await EnsureHashesAsync(
                    sourceFile,
                    VerificationMode.Quick,
                    inMemoryCache,
                    persistenceWriter,
                    onSourceBytesRead,
                    cancellationToken).ConfigureAwait(false);

                List<MediaFile> qualifiedCandidates = new();
                foreach (MediaFile candidate in orderedCandidates)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    MediaFile? quickCand = await TryHashCandidateAsync(candidate, VerificationMode.Quick).ConfigureAwait(false);
                    if (quickCand is null)
                    {
                        continue;
                    }

                    if (quickSource.HeadHash == quickCand.HeadHash &&
                        quickSource.TailHash == quickCand.TailHash)
                    {
                        qualifiedCandidates.Add(quickCand);
                    }
                }

                if (qualifiedCandidates.Count > 0)
                {
                    MediaFile hydratedSource = await EnsureHashesAsync(
                        quickSource,
                        VerificationMode.Full,
                        inMemoryCache,
                        persistenceWriter,
                        onSourceBytesRead,
                        cancellationToken).ConfigureAwait(false);

                    foreach (MediaFile qualifiedCand in qualifiedCandidates)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        MediaFile? hydratedCand = await TryHashCandidateAsync(qualifiedCand, VerificationMode.Full).ConfigureAwait(false);
                        if (hydratedCand is null)
                        {
                            continue;
                        }

                        if (hydratedSource.FullHash == hydratedCand.FullHash)
                        {
                            return new FileMatchStatus(
                                DestinationId: destination.Id,
                                DestinationRootPath: destination.RootPath,
                                Status: MediaStatus.Verified,
                                MatchedFilePath: hydratedCand.FullPath,
                                DestinationHeadHash: hydratedCand.HeadHash,
                                DestinationTailHash: hydratedCand.TailHash,
                                DestinationDeepHash: hydratedCand.DeepHash,
                                DestinationFullHash: hydratedCand.FullHash);
                        }
                    }
                }

                readError?.Throw();

                MediaFile? samePathCandidate = FindSamePath(candidates, sourceFile.RelativePath);

                if (inMemoryCache is not null && samePathCandidate is not null &&
                    inMemoryCache.TryGetValue(samePathCandidate.FullPath, out MediaFile? cachedSamePathFull))
                {
                    samePathCandidate = cachedSamePathFull;
                }

                return new FileMatchStatus(
                    DestinationId: destination.Id,
                    DestinationRootPath: destination.RootPath,
                    Status: samePathCandidate is not null ? MediaStatus.Corrupt : MediaStatus.Missing,
                    MatchedFilePath: samePathCandidate?.FullPath,
                    FailureReason: samePathCandidate is not null
                        ? "Full file bit-for-bit checksum mismatch."
                        : "No candidate matched full file checksum.",
                    DestinationHeadHash: samePathCandidate?.HeadHash,
                    DestinationTailHash: samePathCandidate?.TailHash,
                    DestinationDeepHash: samePathCandidate?.DeepHash,
                    DestinationFullHash: samePathCandidate?.FullHash);
            }
        }

        return new FileMatchStatus(
            DestinationId: destination.Id,
            DestinationRootPath: destination.RootPath,
            Status: MediaStatus.Missing);

        // A backup file that cannot be read may be the match, so it is an error unless another file matches.
        // It is tried only once: with an unplugged backup, every photo would otherwise try every file on it again.
        async Task<MediaFile?> TryHashCandidateAsync(MediaFile candidate, VerificationMode hashMode)
        {
            if (unreadableFiles is not null &&
                unreadableFiles.TryGetValue(candidate.FullPath, out ExceptionDispatchInfo? earlierError))
            {
                readError ??= earlierError;
                return null;
            }

            try
            {
                return await EnsureHashesAsync(
                    candidate,
                    hashMode,
                    inMemoryCache,
                    persistenceWriter,
                    onDestBytesRead,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ExceptionDispatchInfo error = ExceptionDispatchInfo.Capture(ex);
                unreadableFiles?.TryAdd(candidate.FullPath, error);
                readError ??= error;
                return null;
            }
        }
    }

    private static (long Length, string Name) NameAndSizeOf(MediaFile file) =>
        (file.FileLength, Path.GetFileName(file.FullPath).ToUpperInvariant());

    // The exact path comes first: a good file whose name differs only in case must not be reported as the damaged one.
    private static MediaFile? FindSamePath(List<MediaFile> candidates, string relativePath) =>
        candidates.Find(file => string.Equals(file.RelativePath, relativePath, StringComparison.Ordinal)) ??
        candidates.Find(file => string.Equals(file.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));

    // The file at the same path is always compared first, so it differs if another one matched.
    internal static FileMatchStatus WithDifferingFile(
        FileMatchStatus match,
        MediaFile sourceFile,
        Dictionary<long, List<MediaFile>> destinationIndexByLength)
    {
        if (match.Status != MediaStatus.Verified ||
            !destinationIndexByLength.TryGetValue(sourceFile.FileLength, out List<MediaFile>? candidates) ||
            FindSamePath(candidates, sourceFile.RelativePath) is not { } samePath)
        {
            return match;
        }

        // Of two files whose paths differ only in case, the other one may not have been compared.
        return string.Equals(samePath.FullPath, match.MatchedFilePath, StringComparison.OrdinalIgnoreCase)
            ? match
            : match with { DifferingFilePath = samePath.FullPath };
    }

    // Prefer the backup at the same relative path, then the same file name, so identical-size candidates are
    // checked in the order most likely to match and a same-path match is the one reported.
    private static List<MediaFile> OrderByPathAffinity(
        List<MediaFile> candidates,
        string sourceRelativePath,
        string sourceFileName)
    {
        return candidates
            .OrderByDescending(c => string.Equals(c.RelativePath, sourceRelativePath, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(c => string.Equals(
                Path.GetFileName(c.FullPath),
                sourceFileName,
                StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}
