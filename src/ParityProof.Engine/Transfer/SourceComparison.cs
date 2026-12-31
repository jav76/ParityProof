using System;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;

namespace ParityProof.Engine.Transfer;

// Tells whether files on the backups have the same content as one file on the card. The card file is read at most once
// per depth, and not at all if the check already hashed it.
internal sealed class SourceComparison
{
    private readonly MediaFile _sourceFile;
    private (ulong Head, ulong Tail)? _headTailHash;
    private ulong? _deepHash;
    private ulong? _fullHash;

    public SourceComparison(MediaFile sourceFile)
    {
        _sourceFile = sourceFile;
        _deepHash = sourceFile.DeepHash;
        _fullHash = sourceFile.FullHash;

        // A Full check stores the head without the tail.
        if (sourceFile.HeadHash is { } head && sourceFile.TailHash is { } tail)
        {
            _headTailHash = (head, tail);
        }
    }

    // Still true after an exception from the card, which is not the fault of the backup.
    public bool IsReadingSource { get; private set; }

    public async Task<bool> HasSameContentAsync(string path, VerificationMode depth, CancellationToken cancellationToken)
    {
        _headTailHash ??= await ReadSourceAsync(HashHeadTailAsync).ConfigureAwait(false);
        if (await HashHeadTailAsync(path).ConfigureAwait(false) != _headTailHash)
        {
            return false;
        }

        switch (depth)
        {
            case VerificationMode.Deep:
                _deepHash ??= await ReadSourceAsync(HashDeepAsync).ConfigureAwait(false);
                return await HashDeepAsync(path).ConfigureAwait(false) == _deepHash;
            case VerificationMode.Full:
                _fullHash ??= await ReadSourceAsync(HashFullAsync).ConfigureAwait(false);
                return await HashFullAsync(path).ConfigureAwait(false) == _fullHash;
            default:
                return true;
        }

        Task<(ulong Head, ulong Tail)> HashHeadTailAsync(string file) => Task.FromResult(ChunkReader.ComputeHeadTailHash(file));

        Task<ulong> HashDeepAsync(string file) =>
            Task.FromResult(DeepProbeHasher.ComputeDeepHash(file, cancellationToken: cancellationToken));

        async Task<ulong> HashFullAsync(string file) =>
            (await AsyncDoubleBufferedFileHasher.ComputeHashAsync(file, cancellationToken: cancellationToken)
                .ConfigureAwait(false)).FullHash;
    }

    private async Task<T> ReadSourceAsync<T>(Func<string, Task<T>> hashAsync)
    {
        IsReadingSource = true;
        T hash = await hashAsync(_sourceFile.FullPath).ConfigureAwait(false);
        IsReadingSource = false;
        return hash;
    }
}
