using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Keeps colors in the theme. Reads the source text, so it cannot see a color that is put together at run time.
/// </summary>
public sealed class ColorLiteralTests
{
    private const string THEME_FOLDER = "Themes/";

    private static readonly Regex ColorLiteral = new(
        string.Join(
            '|',
            // #RGB, #ARGB, #RRGGBB and #AARRGGBB, but not a character code such as &#160;
            @"(?<![&\w])#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\b",
            @"\b(?:rgb|hsl|hsv)a?\(",
            @"\b(?:Colors|Brushes)\.(?!Transparent\b)\w+",
            @"\b(?:Color|HslColor|HsvColor|Brush|SolidColorBrush)\.(?:From\w+|Parse|TryParse)\b",
            @"\bnew (?:[\w.]+\.)?(?:Color|HslColor|HsvColor)\(",
            @"\bnew (?:[\w.]+\.)?\w*SolidColorBrush\(\s*\d\w*",
            // new(255, 16, 185, 129) in a statement that names a color type. A block starts new statements, unless it
            // is a getter or only returns the color.
            @"\b(?:Color|HslColor|HsvColor|\w*SolidColorBrush)\b" +
            @"(?:[^;{]|\{\s*get;[^}]*\}\s*=|\{\s*(?:get|return)\b)*?\bnew\([^;)]*?\b\d\w*",
            $"(?<=[\"'>=,]\\s*)(?i:{string.Join('|', GetColorNames())})(?=\\s*[\"'<,}}])"));

    [Fact]
    public void App_HasNoColorLiteralsOutsideTheTheme()
    {
        Dictionary<string, string> sources = SourceText.ReadFiles("src/ParityProof.App");

        // Proves that the right folder was read and that the search finds what is there.
        Assert.Contains("ViewModels/MainViewModel.cs", sources.Keys);
        Assert.Contains("Views/MainWindow.axaml", sources.Keys);
        Assert.NotEmpty(FindColorLiterals("Themes/Tokens.axaml", sources["Themes/Tokens.axaml"]));

        Assert.Empty(sources
            .Where(source => !source.Key.StartsWith(THEME_FOLDER, StringComparison.Ordinal))
            .SelectMany(source => FindColorLiterals(source.Key, source.Value)));
    }

    [Theory]
    [InlineData("A.cs", """public string StatusColor => "#10B981";""", "#10B981")]
    [InlineData("A.cs", """string site = "https://example.com"; string color = "#fff";""", "#fff")]
    [InlineData("A.cs", """char quote = '"'; string color = "#80FFFFFF";""", "#80FFFFFF")]
    [InlineData("A.cs", """public string StatusColor => "Crimson";""", "Crimson")]
    [InlineData("A.cs", """public string StatusColor => "rgb(16, 185, 129)";""", "rgb(")]
    [InlineData("A.cs", "IBrush brush = Brushes.LimeGreen;", "Brushes.LimeGreen")]
    [InlineData("A.cs", "Color color = Colors.Red;", "Colors.Red")]
    [InlineData("A.cs", "Color color = Color.Parse(text);", "Color.Parse")]
    [InlineData("A.cs", "Color color = Color.FromRgb(1, 2, 3);", "Color.FromRgb")]
    [InlineData("A.cs", "Color color = new Color(255, 1, 2, 3);", "new Color(")]
    [InlineData("A.cs", "public Avalonia.Media.Color StatusColor => new(255, 16, 185, 129);", "Color StatusColor => new(255")]
    [InlineData("A.cs", "private static readonly Color SAFE_COLOR = new(255, 16, 185, 129);", "Color SAFE_COLOR = new(255")]
    [InlineData("A.cs", "public Color? Fill { get; set; } = new(byte.MaxValue, 16, 1, 2);", "Color? Fill { get; set; } = new(byte.MaxValue, 16")]
    [InlineData("A.cs", "public HslColor GetColor() { return new(1, 160, 0.8, 0.4); }", "HslColor GetColor() { return new(1")]
    [InlineData("A.cs", "brush.Color = new(255, 16, 185, 129);", "Color = new(255")]
    [InlineData("A.cs", "SolidColorBrush brush = new(0xFF10B981);", "SolidColorBrush brush = new(0xFF10B981")]
    [InlineData("A.cs", "IBrush brush = new Avalonia.Media.SolidColorBrush(0xFF10B981);", "new Avalonia.Media.SolidColorBrush(0xFF10B981")]
    [InlineData("A.axaml", """<Border Background="#1E293B"/>""", "#1E293B")]
    [InlineData("A.axaml", """<Border Background="White"/>""", "White")]
    [InlineData("A.axaml", """<Border Background="white"/>""", "white")]
    [InlineData("A.axaml", """<Border Background="{Binding Fill, FallbackValue=Red}"/>""", "Red")]
    [InlineData("A.axaml", "<SolidColorBrush>Red</SolidColorBrush>", "Red")]
    [InlineData("A.axaml", """<Border BoxShadow="0 2 4 0 #40000000"/>""", "#40000000")]
    public void ColorLiteral_IsFound(string fileName, string source, string expected)
    {
        Assert.Equal([$"{fileName}:2: {expected}"], FindColorLiterals(fileName, "\n" + source));
    }

    [Theory]
    [InlineData("A.cs", "// See #104 and Colors.Red")]
    [InlineData("A.cs", "/* The old\n#10B981 */")]
    [InlineData("A.cs", "#region Colors")]
    [InlineData("A.cs", "IBrush brush = Brushes.Transparent;")]
    [InlineData("A.cs", "Color color = GetThemeColor(); Size size = new(16, 16);")]
    [InlineData("A.cs", "public Color Fill { get; } public Size Size { get; } = new(16, 16);")]
    [InlineData("A.cs", "void Draw(Color color) { Size size = new(16, 16); }")]
    [InlineData("A.cs", """string title = "Red Sea.jpg";""")]
    [InlineData("A.axaml", "<!-- The old\n#10B981 -->")]
    [InlineData("A.axaml", """<Border Background="Transparent" BorderBrush="{DynamicResource Line}"/>""")]
    [InlineData("A.axaml", """<TextBlock Text="&#160;&#9208;"/>""")]
    public void OtherText_IsNotMistakenForAColor(string fileName, string source)
    {
        Assert.Empty(FindColorLiterals(fileName, source));
    }

    private static IEnumerable<string> FindColorLiterals(string path, string source)
    {
        string code = SourceText.RemoveComments(path, source);
        return ColorLiteral.Matches(code)
            .Select(match => $"{path}:{code.AsSpan(0, match.Index).Count('\n') + 1}: {match.Value}");
    }

    private static IEnumerable<string> GetColorNames() =>
        typeof(Colors).GetProperties()
            .Select(property => property.Name)
            .Where(name => name != nameof(Colors.Transparent));
}
