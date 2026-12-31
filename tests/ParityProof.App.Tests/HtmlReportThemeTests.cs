using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Reporting;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The HTML report has its own copy of the theme, because it must work as a single file.
/// </summary>
public sealed class HtmlReportThemeTests
{
    private const double MINIMUM_TEXT_CONTRAST = 4.5;
    private const int MARK_WIDTH = 10;
    private const int MARK_HEIGHT = 16;

    private static readonly string[] TokenNames =
    [
        "Line",
        "StatusCorrupt", "StatusMissing", "StatusNotChecked", "StatusPartial", "StatusVerified",
        "SurfacePanel", "SurfaceRaised", "SurfaceWindow",
        "TextMuted", "TextPrimary", "TextSecondary"
    ];

    [AvaloniaFact]
    public async Task Colors_AreTheAppsTokens()
    {
        Dictionary<string, Color> colors = GetColors(await GenerateAsync(), isPaper: false);

        Assert.Equal(TokenNames, colors.Keys.Order(StringComparer.Ordinal));
        Assert.All(colors, color => Assert.Equal(FindColor(color.Key), color.Value));
    }

    [Fact]
    public async Task Paper_IsWhiteWithReadableTextAndEdgesAroundTheMarks()
    {
        string html = await GenerateAsync();
        Dictionary<string, Color> colors = GetColors(html, isPaper: true);

        Assert.All(
            ["SurfaceWindow", "SurfacePanel", "SurfaceRaised"],
            surface => Assert.Equal(Colors.White, colors[surface]));
        Assert.All(
            ["TextPrimary", "TextSecondary", "TextMuted"],
            text => Assert.True(ColorMeasurements.Contrast(colors[text], Colors.White) >= MINIMUM_TEXT_CONTRAST));
        Assert.Contains(
            ".verified, .partial, .missing, .corrupt, .not-checked { stroke: var(--text-primary);",
            html.Split("@media print")[1]);
    }

    // Only the variables may hold a color, so that the two tests above cover the whole page.
    [Fact]
    public async Task Colors_AreWrittenOnlyInTheVariables()
    {
        string html = await GenerateAsync();

        string withoutVariables = Regex.Replace(html, "--[a-z-]+: #[0-9A-F]{6};", string.Empty);

        Assert.DoesNotMatch("#[0-9A-Fa-f]{3,8}\\b|rgba?\\(|hsla?\\(", withoutVariables);
    }

    [AvaloniaTheory]
    [InlineData(StatusKind.NotChecked, "not-checked")]
    [InlineData(StatusKind.Verified, "verified")]
    [InlineData(StatusKind.Partial, "partial")]
    [InlineData(StatusKind.Missing, "missing")]
    [InlineData(StatusKind.Corrupt, "corrupt")]
    public async Task Marks_HaveTheAppsShapeColorAndWording(StatusKind status, string cssClass)
    {
        string html = await GenerateAsync();
        StatusMark mark = new() { Status = status };
        Window window = new() { Content = mark };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Geometry appShape = mark.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single().Data!;

        Match reportMark = Regex.Match(
            html,
            $"<svg class=\"mark {cssClass}\" viewBox=\"0 0 10 16\" aria-hidden=\"true\"><path d=\"([^\"]+)\"/></svg>([^<]+)<");

        Assert.True(reportMark.Success);
        Assert.Equal(mark.Label, reportMark.Groups[2].Value);
        Assert.Equal(GetPixels(appShape), GetPixels(Geometry.Parse(reportMark.Groups[1].Value)));
        Assert.Contains($".{cssClass} {{ fill: var(--status-{cssClass}); }}", html);
        window.Close();
    }

    private static bool[] GetPixels(Geometry shape)
    {
        bool[] pixels = new bool[MARK_WIDTH * MARK_HEIGHT];
        for (int index = 0; index < pixels.Length; index++)
        {
            pixels[index] = shape.FillContains(new Point((index % MARK_WIDTH) + 0.5, (index / MARK_WIDTH) + 0.5));
        }

        Assert.Contains(true, pixels);
        return pixels;
    }

    private static Dictionary<string, Color> GetColors(string html, bool isPaper)
    {
        string[] parts = html.Split("@media print");
        Assert.Equal(2, parts.Length);
        return Regex.Matches(parts[isPaper ? 1 : 0], "--([a-z-]+): (#[0-9A-F]{6});")
            .ToDictionary(
                match => string.Concat(match.Groups[1].Value.Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..])),
                match => Color.Parse(match.Groups[2].Value));
    }

    private static Color FindColor(string token)
    {
        Assert.True(Application.Current!.TryGetResource(token, ThemeVariant.Dark, out object? value), $"{token} does not exist");
        return Assert.IsType<SolidColorBrush>(value).Color;
    }

    // The file is on only one of the two backups, so the report shows every status.
    private static async Task<string> GenerateAsync()
    {
        MediaFile file = new("IMG_0001.CR3", "/card/IMG_0001.CR3", 1, DateTime.UnixEpoch, MediaCategory.PhotoRaw);
        VerificationResultItem result = new(
            file,
            new Dictionary<string, FileMatchStatus>
            {
                ["a"] = new("a", "/a", MediaStatus.Verified),
                ["b"] = new("b", "/b", MediaStatus.Missing)
            });
        VerificationSummary summary = new(
            DateTime.UnixEpoch, "/card", VerificationMode.Quick, 1, 1, 0, 1, 0, 0, OverallSafetyStatus.PartiallyBackedUp, TimeSpan.Zero);
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ParityProof_Theme_{Guid.NewGuid():N}.html");
        try
        {
            await new HtmlReportGenerator().GenerateReportAsync(summary, [result], path);
            return await File.ReadAllTextAsync(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
