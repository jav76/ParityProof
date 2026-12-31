using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The source files of the repository, for tests about what may be written in them.
/// </summary>
internal static class SourceText
{
    private static readonly string[] SourceExtensions = [".cs", ".axaml", ".xaml"];

    // The first group is a string or character, which can contain what looks like the start of a comment.
    private static readonly Regex CSharpComment = new(
        """("(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+')|//[^\n]*|/\*.*?\*/""",
        RegexOptions.Singleline);

    private static readonly Regex XamlComment = new("()<!--.*?-->", RegexOptions.Singleline);

    /// <summary>
    /// The files below a folder of the repository, by their path in that folder. Build output is left out.
    /// </summary>
    public static Dictionary<string, string> ReadFiles(string folder)
    {
        string root = Path.Combine(FindRepositoryRoot(), folder);
        return Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => SourceExtensions.Contains(Path.GetExtension(path)))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(part => part is "bin" or "obj"))
            .ToDictionary(path => path, path => File.ReadAllText(Path.Combine(root, path)));
    }

    /// <summary>
    /// Leaves the line breaks of comments in place, so that line numbers stay right.
    /// </summary>
    public static string RemoveComments(string path, string source)
    {
        Regex comment = path.EndsWith(".cs", StringComparison.Ordinal) ? CSharpComment : XamlComment;
        return comment.Replace(source, match =>
            match.Groups[1].Length > 0 ? match.Value : new string('\n', match.Value.Count(c => c == '\n')));
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ParityProof.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        return folder.FullName;
    }
}
