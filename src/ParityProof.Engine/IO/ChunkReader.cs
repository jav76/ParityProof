using System;
using System.Buffers;
using System.IO;
using ParityProof.Engine.Hashing;
using Microsoft.Win32.SafeHandles;

namespace ParityProof.Engine.IO;

public static class ChunkReader
{
    public const int DEFAULT_CHUNK_SIZE = 64 * 1024; // 64 KB

    internal const string ENDED_EARLY_MESSAGE = "The file ended before all of it could be read.";

    public static (ulong HeadHash, ulong TailHash) ComputeHeadTailHash(
        SafeFileHandle handle,
        long fileLength,
        int chunkSize = DEFAULT_CHUNK_SIZE)
    {
        if (fileLength <= 0)
        {
            return (0UL, 0UL);
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            int headBytesToRead = (int)Math.Min((long)chunkSize, fileLength);
            Span<byte> headSpan = rented.AsSpan(0, headBytesToRead);
            ReadExact(handle, headSpan, fileOffset: 0);
            ulong headHash = SimdHasher.Hash64(headSpan);

            if (fileLength <= chunkSize)
            {
                return (headHash, headHash);
            }

            int tailBytesToRead = (int)Math.Min((long)chunkSize, fileLength);
            Span<byte> tailSpan = rented.AsSpan(0, tailBytesToRead);
            long tailOffset = fileLength - tailBytesToRead;
            ReadExact(handle, tailSpan, fileOffset: tailOffset);
            ulong tailHash = SimdHasher.Hash64(tailSpan);

            return (headHash, tailHash);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    // A hash of fewer bytes than asked for would be the same for every file that is cut off at that point.
    internal static void ReadExact(SafeFileHandle handle, Span<byte> destination, long fileOffset)
    {
        int totalRead = 0;
        while (totalRead < destination.Length)
        {
            int bytesRead = RandomAccess.Read(handle, destination.Slice(totalRead), fileOffset + totalRead);
            if (bytesRead <= 0)
            {
                throw new EndOfStreamException(ENDED_EARLY_MESSAGE);
            }

            totalRead += bytesRead;
        }
    }

    public static (ulong HeadHash, ulong TailHash) ComputeHeadTailHash(
        string filePath,
        int chunkSize = DEFAULT_CHUNK_SIZE)
    {
        using SafeFileHandle handle = File.OpenHandle(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            FileOptions.SequentialScan);

        return ComputeHeadTailHash(handle, RandomAccess.GetLength(handle), chunkSize);
    }
}
