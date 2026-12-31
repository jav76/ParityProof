using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Describes parts of a <see cref="ParityMap"/> in words.
/// </summary>
internal static class ParityMapText
{
    /// <summary>
    /// Returns for example "frames 4660 to 4783". Files without a frame number are named instead.
    /// </summary>
    public static string DescribeFiles(ParityMap map, ParityMapRange range)
    {
        int lastFileIndex = range.FirstFileIndex + range.FileCount - 1;
        string firstPath = map.Files[range.FirstFileIndex].SourceFile.RelativePath;
        string lastPath = map.Files[lastFileIndex].SourceFile.RelativePath;
        if (range.FileCount == 1)
        {
            return Path.GetFileName(firstPath);
        }

        string first = map.GetFrameNumber(range.FirstFileIndex);
        string last = map.GetFrameNumber(lastFileIndex);
        bool isNumbered = first.Length > 0 && last.Length > 0;
        if (!isNumbered)
        {
            first = Path.GetFileName(firstPath);
            last = Path.GetFileName(lastPath);
        }

        (string firstFolder, string lastFolder) = GetFolderNames(firstPath, lastPath);
        if (firstFolder != lastFolder)
        {
            // Every folder can use the same numbers.
            first += $" in {firstFolder}";
            last += $" in {lastFolder}";
        }

        string files = first == last ? first : $"{first} to {last}";
        return isNumbered ? $"{(first == last ? "frame" : "frames")} {files}" : files;
    }

    /// <summary>
    /// Returns for example "992 verified, 176 missing, 1 corrupt". Statuses without files are left out.
    /// </summary>
    public static string DescribeCounts(IEnumerable<ParityMapCell> cells)
    {
        int verified = 0;
        int missing = 0;
        int corrupt = 0;
        int notChecked = 0;
        foreach (ParityMapCell cell in cells)
        {
            verified += cell.VerifiedCount;
            missing += cell.MissingCount;
            corrupt += cell.CorruptCount;
            notChecked += cell.NotCheckedCount;
        }

        string[] counts = new (int Count, string Name)[]
            {
                (verified, "verified"), (missing, "missing"), (corrupt, "corrupt"), (notChecked, "not checked")
            }
            .Where(status => status.Count > 0)
            .Select(status => $"{status.Count:N0} {status.Name}")
            .ToArray();
        return counts.Length == 0 ? "no files" : string.Join(", ", counts);
    }

    /// <summary>
    /// Returns the end of both folder paths, as short as possible, but long enough to tell different folders apart.
    /// </summary>
    private static (string First, string Second) GetFolderNames(string firstPath, string secondPath)
    {
        string[] first = firstPath.Split('/')[..^1];
        string[] second = secondPath.Split('/')[..^1];
        int depth = 1;
        while (depth < Math.Max(first.Length, second.Length) && GetEnd(first, depth) == GetEnd(second, depth))
        {
            depth++;
        }

        return (GetEnd(first, depth), GetEnd(second, depth));

        static string GetEnd(string[] folders, int depth) =>
            folders.Length == 0 ? "the top folder" : string.Join('/', folders.TakeLast(depth));
    }
}
