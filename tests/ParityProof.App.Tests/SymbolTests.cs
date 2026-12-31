using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Keeps emoji and symbol characters out of the app. They look different on every system, and screen readers read them
/// aloud. Use an icon from Themes/Icons.axaml instead.
/// </summary>
public sealed class SymbolTests
{
    // Shortened text, a dot between two values, and the sign between a width and a height
    private static readonly Regex Allowed = new(@"\u2026|(?<= )\u2022(?= )|(?<=[\d}] )\u00D7(?= [\d{])");

    private static readonly Regex Escape = new(@"\\(?:u(?<code>[0-9a-fA-F]{4})|U(?<code>[0-9a-fA-F]{8})|x(?<code>[0-9a-fA-F]{1,4}))");

    [Fact]
    public void App_UsesNoSymbolsAsIcons()
    {
        Dictionary<string, string> sources = SourceText.ReadFiles("src");

        // Proves that the right folder was read.
        Assert.Contains("ParityProof.App/Views/MainWindow.axaml", sources.Keys);
        Assert.Contains("ParityProof.App/ViewModels/MainViewModel.cs", sources.Keys);
        Assert.Contains("ParityProof.Engine/Reporting/ReportMark.cs", sources.Keys);

        Assert.Empty(sources.SelectMany(source => FindSymbols(source.Key, source.Value)));
    }

    [Theory]
    [InlineData("A.axaml", "<Button Content=\"\u2715\"/>", "U+2715")]
    [InlineData("A.axaml", "<Button Content=\"Next \u203A\"/>", "U+203A")]
    [InlineData("A.axaml", "<Button Content=\"\u00D7\"/>", "U+00D7")]
    [InlineData("A.axaml", "<Button Content=\"\u2022\"/>", "U+2022")]
    [InlineData("A.axaml", "<MenuItem Header=\"\U0001F4C1 Reveal\"/>", "U+1F4C1")]
    [InlineData("A.axaml", "<TextBlock Text=\"&#9208; Pause\"/>", "U+23F8")]
    [InlineData("A.axaml", "<TextBlock Text=\"&#x1F4F7;\"/>", "U+1F4F7")]
    [InlineData("A.axaml", "<TextBlock Text=\"&#xE711;\" FontFamily=\"Symbols\"/>", "U+E711")]
    [InlineData("A.cs", "string text = \"\u25B6 Resume\";", "U+25B6")]
    [InlineData("A.cs", """string text = "\u25B6 Resume";""", "U+25B6")]
    [InlineData("A.cs", """string text = "\uD83D\uDCF7";""", "U+1F4F7")]
    [InlineData("A.cs", """string text = "\U0001F4F7";""", "U+1F4F7")]
    [InlineData("A.cs", """char mark = '\x2713';""", "U+2713")]
    public void Symbol_IsFound(string fileName, string source, string expected)
    {
        Assert.Equal([$"{fileName}:2: {expected}"], FindSymbols(fileName, "\n" + source));
    }

    [Theory]
    [InlineData("A.axaml", "<!-- The old \u2715 -->")]
    [InlineData("A.axaml", "<TextBlock Text=\"Backup &amp; check: 5 + 3 &lt; 9&#160;files\"/>")]
    [InlineData("A.cs", "// Was \u25B6 before")]
    [InlineData("A.cs", "string text = \"Fotos für später, 写真\";")]
    [InlineData("A.cs", "string text = $\"{width} \u00D7 {height} \u2022 8192 \u00D7 5464 \u2022 DCIM\u2026\";")]
    public void OtherText_IsNotMistakenForASymbol(string fileName, string source)
    {
        Assert.Empty(FindSymbols(fileName, source));
    }

    private static IEnumerable<string> FindSymbols(string path, string source) =>
        SourceText.RemoveComments(path, source)
            .Split('\n')
            .SelectMany((line, index) => Allowed.Replace(Decode(line), string.Empty)
                .EnumerateRunes()
                .Where(IsSymbol)
                .Select(rune => $"{path}:{index + 1}: U+{rune.Value:X4}"));

    private static string Decode(string line)
    {
        string text = Escape.Replace(line, match =>
        {
            int code = int.Parse(match.Groups["code"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return code > char.MaxValue ? char.ConvertFromUtf32(code) : ((char)code).ToString();
        });
        return WebUtility.HtmlDecode(text);
    }

    private static bool IsSymbol(Rune rune) =>
        !rune.IsAscii &&
        !Rune.IsLetterOrDigit(rune) &&
        !Rune.IsWhiteSpace(rune) &&
        Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark);
}
