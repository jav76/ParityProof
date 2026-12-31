using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

internal static class BackupNames
{
    /// <summary>
    /// Adds parent folders to names that occur more than once: "Photos" becomes "Samsung T7/Photos". The names get as
    /// short as possible, but long enough to tell the backups apart. A name that the user chose stays in front of them:
    /// "Archive (Samsung T7/Photos)".
    /// </summary>
    public static IReadOnlyList<BackupDestination> MakeDistinct(IReadOnlyList<BackupDestination> backups)
    {
        BackupDestination[] named = backups.ToArray();
        foreach (IGrouping<string, int> sameName in Enumerable.Range(0, backups.Count)
            .GroupBy(index => backups[index].Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1))
        {
            string[][] folders = sameName
                .Select(index => backups[index].RootPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
                .ToArray();
            int depth = 2;
            while (depth < folders.Max(path => path.Length) && !AreDistinct(folders, depth))
            {
                depth++;
            }

            foreach ((int index, string[] path) in sameName.Zip(folders))
            {
                string name = backups[index].Name;
                string end = GetEnd(path, depth);
                named[index] = backups[index] with
                {
                    Name = string.Equals(name, path.LastOrDefault(), StringComparison.OrdinalIgnoreCase) ? end : $"{name} ({end})"
                };
            }
        }

        // The user can also choose a name that looks like one of these.
        foreach (int index in Enumerable.Range(0, named.Length)
            .GroupBy(index => named[index].Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group))
        {
            named[index] = named[index] with { Name = $"{backups[index].Name} ({backups[index].RootPath})" };
        }

        return named;
    }

    /// <summary>
    /// Leaves out parts of a name that it shares with others: "Wedding Backup 2" becomes "Wed…2". What remains is the
    /// start, and every place where another name goes on differently.
    /// </summary>
    /// <param name="context">The number of characters to keep at each of these places.</param>
    public static string Shorten(string name, IEnumerable<string> otherNames, int context)
    {
        string[] characters = SplitCharacters(name);
        bool[] isKept = new bool[characters.Length];
        Array.Fill(isKept, true, 0, Math.Min(context, characters.Length));
        foreach (string[] other in otherNames.Select(SplitCharacters))
        {
            int shared = characters.Zip(other).TakeWhile(pair => pair.First == pair.Second).Count();

            // When one name starts with the other, only the last character they share shows where the shorter one ends.
            bool oneStartsWithTheOther = shared == characters.Length || shared == other.Length;
            int start = oneStartsWithTheOther ? Math.Max(shared - 1, 0) : shared;
            Array.Fill(isKept, true, start, Math.Min(shared + context, characters.Length) - start);
        }

        StringBuilder result = new();
        for (int index = 0; index < characters.Length; index++)
        {
            bool continuesGap = index > 0 && !isKept[index - 1];
            bool isGapOfOne = !continuesGap && (index + 1 == characters.Length || isKept[index + 1]);
            if (isKept[index] || isGapOfOne)
            {
                result.Append(characters[index]);
            }
            else if (!continuesGap)
            {
                result.Append('\u2026');
            }
        }

        return result.ToString();
    }

    // An accent or an emoji can take several chars, which must stay together.
    private static string[] SplitCharacters(string name)
    {
        int[] starts = StringInfo.ParseCombiningCharacters(name);
        return starts.Zip([.. starts.Skip(1), name.Length], (start, end) => name[start..end]).ToArray();
    }

    private static bool AreDistinct(string[][] folders, int depth) =>
        folders.Select(path => GetEnd(path, depth)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == folders.Length;

    private static string GetEnd(string[] path, int depth) => string.Join('/', path.TakeLast(depth));
}
