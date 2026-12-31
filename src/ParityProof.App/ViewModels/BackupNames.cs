using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

internal static class BackupNames
{
    /// <summary>
    /// Adds parent folders to names that occur more than once: "Photos" becomes "Samsung T7/Photos". The names get as
    /// short as possible, but long enough to tell the backups apart.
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
                named[index] = backups[index] with { Name = GetEnd(path, depth) };
            }
        }

        return named;
    }

    private static bool AreDistinct(string[][] folders, int depth) =>
        folders.Select(path => GetEnd(path, depth)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == folders.Length;

    private static string GetEnd(string[] path, int depth) => string.Join('/', path.TakeLast(depth));
}
