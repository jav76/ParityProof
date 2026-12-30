using System;
using System.Collections.Generic;
using System.IO;

namespace ParityProof.Engine.IO;

/// <summary>
/// Finds out where a folder really is, so that two paths to the same folder can be recognized.
/// </summary>
internal static class RealPath
{
    private const int MAX_LINKS = 40;

    /// <summary>
    /// Follows the links in every part of the path and spells each part as it is on the drive. Parts that cannot be
    /// looked up stay as they are.
    /// </summary>
    public static string Resolve(string path)
    {
        Stack<string> remainingParts = new();
        string fullPath = Path.GetFullPath(path);
        string resolved = Path.GetPathRoot(fullPath)!;
        PushParts(fullPath[resolved.Length..], remainingParts);
        int followedLinks = 0;
        while (remainingParts.TryPop(out string? part))
        {
            if (part == ".")
            {
                continue;
            }

            // Goes up from where the links before it lead to, which is not the folder named before it in the text.
            if (part == "..")
            {
                resolved = Path.GetDirectoryName(resolved) ?? resolved;
                continue;
            }

            string current = Path.Combine(resolved, FindNameOnDrive(resolved, part));
            string? target = followedLinks < MAX_LINKS ? ReadLinkTarget(current) : null;
            if (target is null)
            {
                resolved = current;
                continue;
            }

            followedLinks++;
            string targetRoot = Path.GetPathRoot(target)!;
            if (targetRoot.Length > 0)
            {
                resolved = Path.GetFullPath(targetRoot, resolved);
            }

            PushParts(target[targetRoot.Length..], remainingParts);
        }

        return resolved;
    }

    /// <summary>
    /// Both paths must come from <see cref="Resolve"/>.
    /// </summary>
    public static bool IsSameOrInside(string path, string folder)
    {
        string relativePath = Path.GetRelativePath(folder, path);
        return relativePath != ".." &&
            !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !Path.IsPathRooted(relativePath);
    }

    private static void PushParts(string path, Stack<string> parts)
    {
        string[] names = path.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        for (int i = names.Length - 1; i >= 0; i--)
        {
            parts.Push(names[i]);
        }
    }

    private static string FindNameOnDrive(string folder, string name)
    {
        string? nameInOtherCase = null;
        try
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(folder))
            {
                string entryName = Path.GetFileName(entry);
                if (entryName == name)
                {
                    return name;
                }

                if (string.Equals(entryName, name, StringComparison.OrdinalIgnoreCase))
                {
                    nameInOtherCase = entryName;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return name;
        }

        return nameInOtherCase ?? name;
    }

    private static string? ReadLinkTarget(string path)
    {
        try
        {
            return new DirectoryInfo(path).LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
