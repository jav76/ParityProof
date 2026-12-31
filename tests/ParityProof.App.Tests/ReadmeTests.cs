using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Keeps the README in step with the app. Bold words in it are words of the app, except when a colon follows: those are
/// labels of a list.
/// </summary>
public sealed class ReadmeTests
{
    // Files with words that the window shows but no axaml file has. Not all code, because names there look like words too.
    private static readonly string[] _codeWithWords =
    [
        "ParityProof.App/ViewModels/BackupDestinationViewModel.cs",
        "ParityProof.App/ViewModels/MainViewModel.Verdict.cs",
        "ParityProof.Core/Models/SafetyVerdict.cs"
    ];

    private static readonly string _root = SourceText.FindRepositoryRoot();

    private static readonly string _readme = File.ReadAllText(Path.Combine(_root, "README.md")).ReplaceLineEndings("\n");

    [AvaloniaFact]
    public void BoldWords_AreInTheApp()
    {
        string[] named = Regex.Matches(_readme, @"\*\*([^*\n]+)\*\*:?")
            .Where(match => !match.Value.EndsWith(':') && !match.Groups[1].Value.EndsWith(':'))
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToArray();
        HashSet<string> shown = FindWordsOfTheApp().Select(IgnoreNumbers).ToHashSet();
        string[] unknown = named.Where(words => !shown.Contains(IgnoreNumbers(words))).ToArray();

        // Proves that the README was understood.
        Assert.Contains("Check backups", named);
        Assert.Contains("This card is safe to format", named);
        Assert.Contains("Photos and Videos", named);
        Assert.Contains("All Camera Media (with Sidecars)", named);
        Assert.Empty(unknown);
    }

    [Fact]
    public void Shortcuts_AreThoseOfTheApp()
    {
        string[] rows = Regex.Matches(_readme, @"^\| (.+) \| (`.+`) \|$", RegexOptions.Multiline)
            .Select(match => $"{match.Groups[1].Value}: {match.Groups[2].Value.Replace("`", string.Empty)}")
            .ToArray();
        IEnumerable<string> keys = Regex.Matches(_readme, @"`(Ctrl\+[^`]+|F\d+|Esc)`").Select(match => match.Groups[1].Value);

        Assert.Contains("Check the backups: Ctrl+R or F5", rows);
        Assert.Empty(rows.Except(Shortcuts.All.Select(shortcut => $"{shortcut.Action}: {shortcut.AllKeys}")));
        Assert.Empty(keys.Except(Shortcuts.All.SelectMany(shortcut => shortcut.AllKeys.Split(" or "))));
    }

    [Fact]
    public void Pictures_ExistAndHaveAText()
    {
        (string Text, string File)[] shown = Regex.Matches(_readme, @"!\[([^\]]*)\]\(([^)]+)\)")
            .Select(match => (match.Groups[1].Value, match.Groups[2].Value))
            .ToArray();

        Assert.All(shown, picture => Assert.InRange(picture.Text.Length, 40, 500));
        Assert.Equal(
            Directory.GetFiles(Path.Combine(_root, ReadmePictureTests.FOLDER))
                .Select(path => $"{ReadmePictureTests.FOLDER}/{Path.GetFileName(path)}")
                .Order(StringComparer.Ordinal),
            shown.Select(picture => picture.File).Order(StringComparer.Ordinal));
    }

    // Flatpak gives every app its own data folder, named after its ID.
    [Fact]
    public void SettingsFolderOfTheFlatpak_HasItsAppId()
    {
        string script = File.ReadAllText(Path.Combine(_root, "packaging/linux/build-flatpak.sh"));
        string appId = Regex.Match(script, "^APP_ID=\"(.+)\"", RegexOptions.Multiline).Groups[1].Value;

        Assert.Contains($"`~/.var/app/{appId}/data/ParityProof`", _readme);
    }

    private static IEnumerable<string> FindWordsOfTheApp()
    {
        Dictionary<string, string> sources = SourceText.ReadFiles("src")
            .ToDictionary(source => source.Key, source => SourceText.RemoveComments(source.Key, source.Value));
        IEnumerable<string> inViews = sources
            .Where(source => source.Key.EndsWith(".axaml", StringComparison.Ordinal))
            .SelectMany(source => Regex.Matches(source.Value, "(?:\\bText|\\bContent|\\bHeader|Property=\"Label\" Value)=\"([^\"{]+)\""))
            .Select(match => match.Groups[1].Value);
        IEnumerable<string> inCode = _codeWithWords
            .SelectMany(path => Regex.Matches(sources[path], "(?<!\\$)\"([^\"\\n]+)\""))
            .Select(match => match.Groups[1].Value);

        MainViewModel viewModel = DesignTimeData.MainViewModel;
        return
        [
            .. inViews,
            .. inCode,
            .. VerificationModeOption.All.Select(option => option.Name),
            .. viewModel.Setup.FilterPresets.Select(preset => preset.Name),
            .. Enum.GetNames<ThemeChoice>(),
            viewModel.CopyButtonText
        ];
    }

    private static string IgnoreNumbers(string words) => Regex.Replace(words, @"\d[\d,]*", "0");
}
