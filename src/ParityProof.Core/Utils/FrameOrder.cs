using System;
using System.Collections.Generic;
using ParityProof.Core.Models;

namespace ParityProof.Core.Utils;

/// <summary>
/// Puts files in the order they were shot: by folder, then by the number at the end of the file name. Sorting by name
/// alone would put every MVI_ video after every IMG_ photo.
/// </summary>
internal static class FrameOrder
{
    public static VerificationResultItem[] Sort(IReadOnlyList<VerificationResultItem> results)
    {
        VerificationResultItem[] files = new VerificationResultItem[results.Count];
        SortKey[] keys = new SortKey[results.Count];
        for (int index = 0; index < files.Length; index++)
        {
            files[index] = results[index];
            keys[index] = new SortKey(results[index].SourceFile.RelativePath);
        }

        Array.Sort(keys, files);
        return files;
    }

    /// <summary>
    /// Returns for each file its position in the order of <see cref="Sort"/>.
    /// </summary>
    public static int[] GetPositions(IReadOnlyList<MediaFile> files)
    {
        int[] sorted = new int[files.Count];
        SortKey[] keys = new SortKey[files.Count];
        for (int index = 0; index < sorted.Length; index++)
        {
            sorted[index] = index;
            keys[index] = new SortKey(files[index].RelativePath);
        }

        Array.Sort(keys, sorted);
        int[] positions = new int[sorted.Length];
        for (int position = 0; position < sorted.Length; position++)
        {
            positions[sorted[position]] = position;
        }

        return positions;
    }

    /// <summary>
    /// Returns the digits at the end of the file name, or an empty string if it does not end with a number.
    /// </summary>
    public static string GetFrameNumber(string relativePath) => new SortKey(relativePath).FrameNumber.ToString();

    private readonly struct SortKey : IComparable<SortKey>
    {
        private readonly string _path;
        private readonly int _nameStart;
        private readonly int _numberStart;
        private readonly int _numberEnd;

        public SortKey(string relativePath)
        {
            _path = relativePath;
            _nameStart = relativePath.LastIndexOf('/') + 1;

            int extensionStart = relativePath.LastIndexOf('.');
            _numberEnd = extensionStart >= _nameStart ? extensionStart : relativePath.Length;
            _numberStart = _numberEnd;
            while (_numberStart > _nameStart && char.IsAsciiDigit(relativePath[_numberStart - 1]))
            {
                _numberStart--;
            }
        }

        public ReadOnlySpan<char> FrameNumber => _path.AsSpan(_numberStart, _numberEnd - _numberStart);

        private ReadOnlySpan<char> Folder => _path.AsSpan(0, _nameStart);

        private ReadOnlySpan<char> Name => _path.AsSpan(_nameStart);

        public int CompareTo(SortKey other)
        {
            int order = CompareText(Folder, other.Folder);
            if (order == 0)
            {
                order = CompareFrameNumbers(FrameNumber, other.FrameNumber);
            }

            return order != 0 ? order : CompareText(Name, other.Name);
        }

        // The case-sensitive comparison keeps folders apart that differ only by case, which Linux allows.
        private static int CompareText(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
        {
            int order = left.CompareTo(right, StringComparison.OrdinalIgnoreCase);
            return order != 0 ? order : left.SequenceCompareTo(right);
        }

        // Compares digits instead of parsing them, because a name can hold more digits than any integer type.
        private static int CompareFrameNumbers(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
        {
            if (left.IsEmpty || right.IsEmpty)
            {
                return left.IsEmpty.CompareTo(right.IsEmpty);
            }

            ReadOnlySpan<char> leftDigits = left.TrimStart('0');
            ReadOnlySpan<char> rightDigits = right.TrimStart('0');
            return leftDigits.Length != rightDigits.Length
                ? leftDigits.Length.CompareTo(rightDigits.Length)
                : leftDigits.SequenceCompareTo(rightDigits);
        }
    }
}
