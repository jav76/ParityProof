using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Reporting;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class HtmlReportStripTests : IDisposable
{
    private const string STUDIO = "/mnt/studio";
    private const string TRAVEL = "/mnt/travel";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ParityProof_Strip_{Guid.NewGuid():N}.html");

    [Fact]
    public async Task Strips_ShowEveryFileOfASmallCardInFrameOrder()
    {
        string html = await GenerateAsync(
            Result("DCIM/101CANON/IMG_0001.CR3", (STUDIO, MediaStatus.Verified), (TRAVEL, MediaStatus.Corrupt)),
            Result("DCIM/100CANON/IMG_4003.CR3", (STUDIO, MediaStatus.Verified), (TRAVEL, MediaStatus.Pending)),
            Result("DCIM/100CANON/MVI_4002.MP4", (STUDIO, MediaStatus.Verified), (TRAVEL, MediaStatus.Missing)),
            Result("DCIM/100CANON/IMG_4001.CR3", (STUDIO, MediaStatus.Verified), (TRAVEL, MediaStatus.Verified)));

        Strip[] strips = GetStrips(html);
        Assert.Equal([STUDIO, TRAVEL], strips.Select(strip => strip.Label));
        Assert.Equal(["verified", "verified", "verified", "verified"], strips[0].Statuses);
        Assert.Equal(["verified", "missing", "not-checked", "corrupt"], strips[1].Statuses);
        Assert.Equal("4 verified", strips[0].Counts);
        Assert.Equal("1 verified, 1 missing, 1 corrupt, 1 not checked", strips[1].Counts);
        Assert.Equal(
            [
                "DCIM/100CANON/IMG_4001.CR3: 1 verified",
                "DCIM/100CANON/MVI_4002.MP4: 1 missing",
                "DCIM/100CANON/IMG_4003.CR3: 1 not checked",
                "DCIM/101CANON/IMG_0001.CR3: 1 corrupt"
            ],
            strips[1].Titles);
        Assert.Contains(">Each mark is one file, in folder and frame order. Only these backups were checked.<", html);
    }

    [Fact]
    public async Task Strips_OneProblemFileOnALargeCard_IsStillVisible()
    {
        VerificationResultItem[] results = Enumerable.Range(0, 20_000)
            .Select(index => Result(
                $"DCIM/{100 + (index / 1_000)}CANON/IMG_{index % 1_000:D4}.CR3",
                (STUDIO, index == 12_345 ? MediaStatus.Corrupt : MediaStatus.Verified),
                (TRAVEL, index == 19_999 ? MediaStatus.Missing : MediaStatus.Verified)))
            .ToArray();

        string html = await GenerateAsync(results);

        Strip[] strips = GetStrips(html);
        Assert.All(strips, strip => Assert.Equal(100, strip.Statuses.Length));
        Assert.Equal(61, Array.IndexOf(strips[0].Statuses, "corrupt"));
        Assert.Equal(99, strips[0].Statuses.Count(status => status == "verified"));
        Assert.Equal(99, Array.IndexOf(strips[1].Statuses, "missing"));
        Assert.Equal(99, strips[1].Statuses.Count(status => status == "verified"));
        Assert.Equal($"{19_999:N0} verified, 1 corrupt", strips[0].Counts);
        Assert.Equal(
            "DCIM/112CANON/IMG_0200.CR3 to DCIM/112CANON/IMG_0399.CR3: 199 verified, 1 corrupt",
            strips[0].Titles[61]);
        Assert.Contains(">Each mark stands for up to 200 files, in folder and frame order. " +
            "It shows the most serious result among them. Only these backups were checked.<", html);
    }

    [Fact]
    public async Task Strips_FileWithoutAResultForABackup_IsNotChecked()
    {
        string html = await GenerateAsync(
            Result("IMG_0001.CR3", (STUDIO, MediaStatus.Verified), (TRAVEL, MediaStatus.Verified)),
            Result("IMG_0002.CR3", (STUDIO, MediaStatus.Verified)));

        Strip travel = GetStrips(html)[1];
        Assert.Equal(["verified", "not-checked"], travel.Statuses);
        Assert.Equal("1 verified, 1 not checked", travel.Counts);
    }

    [Fact]
    public async Task Strips_BackupsWithTheSameFolderName_StayApart()
    {
        string html = await GenerateAsync(
            Result("IMG_0001.CR3", ("/mnt/a/Backup", MediaStatus.Verified), ("/mnt/b/Backup", MediaStatus.Missing)));

        Strip[] strips = GetStrips(html);
        Assert.Equal(["/mnt/a/Backup", "/mnt/b/Backup"], strips.Select(strip => strip.Label));
        Assert.Equal(["1 verified", "1 missing"], strips.Select(strip => strip.Counts));
    }

    [Fact]
    public async Task Strips_NamesWithMarkup_AreShownAsText()
    {
        const string FILE = "DCIM/</title><script>alert('1')</script>&\".CR3";
        const string ROOT = "/mnt/\"><script>alert(2)</script>&amp;'";

        string html = await GenerateAsync(Result(FILE, (ROOT, MediaStatus.Missing)));

        Strip strip = Assert.Single(GetStrips(html));
        Assert.Equal(ROOT, strip.Label);
        Assert.Equal($"{FILE}: 1 missing", Assert.Single(strip.Titles));
        Assert.DoesNotContain("<script", html);
    }

    [Theory]
    [InlineData(VerificationMode.SuperFast, true)]
    [InlineData(VerificationMode.Quick, false)]
    [InlineData(VerificationMode.Full, false)]
    public async Task Legend_SaysWhatVerifiedMeansInSuperFastMode(VerificationMode mode, bool expected)
    {
        string html = await GenerateAsync(
            mode,
            Result("IMG_0001.CR3", (STUDIO, MediaStatus.Verified), (TRAVEL, MediaStatus.Missing)));

        Assert.Equal(
            expected,
            html.Contains("Super-Fast compares only names and sizes, so a verified file is one with the same name and size."));
    }

    [Fact]
    public async Task Report_NeedsNothingFromTheNetwork()
    {
        string html = await GenerateAsync(Result("IMG_0001.CR3", (STUDIO, MediaStatus.Verified)));

        Assert.All(
            ["http", "//", "src=", "href=", "url(", "@import", "<link", "<script"],
            reference => Assert.DoesNotContain(reference, html, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        File.Delete(_path);
    }

    private static VerificationResultItem Result(string relativePath, params (string Root, MediaStatus Status)[] statuses)
    {
        MediaFile file = new(
            relativePath,
            "/card/" + relativePath,
            1024,
            new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc),
            MediaCategory.PhotoRaw);
        return new VerificationResultItem(
            file,
            statuses.ToDictionary(entry => entry.Root, entry => new FileMatchStatus(entry.Root, entry.Root, entry.Status)));
    }

    private static Strip[] GetStrips(string html) =>
        Regex.Matches(html, "<div class=\"backup\">.*?</svg>\\s*</div>", RegexOptions.Singleline)
            .Select(match => ReadStrip(XElement.Parse(match.Value)))
            .ToArray();

    private static Strip ReadStrip(XElement backup)
    {
        string label = backup.Element("h3")!.Value;
        string counts = backup.Element("p")!.Value;
        XElement strip = backup.Element("svg")!;
        Assert.Equal($"{label}: {counts}", strip.Attribute("aria-label")!.Value);
        XElement[] marks = strip.Elements("path").ToArray();
        return new Strip(
            label,
            counts,
            marks.Select(mark => mark.Attribute("class")!.Value).ToArray(),
            marks.Select(mark => mark.Element("title")!.Value).ToArray());
    }

    private Task<string> GenerateAsync(params VerificationResultItem[] results) =>
        GenerateAsync(VerificationMode.Quick, results);

    private async Task<string> GenerateAsync(VerificationMode mode, params VerificationResultItem[] results)
    {
        VerificationSummary summary = new(
            DateTime.UtcNow,
            "/card",
            mode,
            results.Length,
            results.Length,
            0,
            0,
            0,
            0,
            OverallSafetyStatus.UnsafeToFormat,
            TimeSpan.Zero);
        await new HtmlReportGenerator().GenerateReportAsync(summary, results, _path);
        return await File.ReadAllTextAsync(_path);
    }

    private sealed record Strip(string Label, string Counts, string[] Statuses, string[] Titles);
}
