using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Matching;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// A photo in a format that ParityProof did not know was skipped without a word, and the card was called safe.
/// </summary>
public sealed class SkippedFileTypeTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _backupDir;

    public SkippedFileTypeTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_Skipped_" + Guid.NewGuid().ToString("N"));
        _cardDir = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        _backupDir = Directory.CreateDirectory(Path.Combine(_rootDir, "backup")).FullName;
    }

    [Theory]
    [InlineData("DSC00001.HIF")]
    [InlineData("DSC_0001.NRW")]
    [InlineData("IMGP0001.PEF")]
    [InlineData("SAM_0001.SRW")]
    [InlineData("GOPR0001.GPR")]
    [InlineData("L1000001.RWL")]
    [InlineData("CF000001.IIQ")]
    [InlineData("B0000001.3FR")]
    [InlineData("SDIM0001.X3F")]
    [InlineData("CF000002.EIP")]
    [InlineData("20260101_0001.JXL")]
    public async Task PhotoWithoutABackup_IsUnsafeWithTheDefaultFilter(string name)
    {
        WriteOnCardAndBackup("IMG_0001.JPG");
        WriteOnCard(name);

        VerificationSummary summary = await VerifyAsync(FilterPreset.PhotosOnly);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(1, summary.MissingFiles);
        Assert.Empty(summary.SkippedFileTypes);
    }

    [Theory]
    [InlineData("A001C001.CRM")]
    [InlineData("DSC_0001.NEV")]
    [InlineData("VID_0001.INSV")]
    [InlineData("DSC_0001.WAV")]
    [InlineData("ZOOM0001.MP3")]
    [InlineData("Recording 1.m4a")]
    [InlineData("New Recording.qta")]
    [InlineData("250101_001.AAC")]
    [InlineData("TASCAM_0001.AIFF")]
    [InlineData("TAKE_0001.FLAC")]
    [InlineData("T0001.BWF")]
    [InlineData("DA3000_0001.DFF")]
    [InlineData("DS500001.DS2")]
    [InlineData("CAM_20260101_0001_D.OSV")]
    [InlineData("C0001.RSV")]
    [InlineData("GX010001.TREC")]
    public async Task VideoOrRecordingWithoutABackup_IsUnsafeWithTheVideoFilter(string name)
    {
        WriteOnCard(name);

        VerificationSummary summary = await VerifyAsync(FilterPreset.PhotosAndVideos);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
    }

    [Fact]
    public async Task FilesLeftOutByTheFilter_AreCountedByTypeWithMediaFirst()
    {
        WriteOnCardAndBackup("DCIM/IMG_0001.JPG");
        WriteOnCard("MISC/INDEX.CTG");
        WriteOnCard("MISC/AUTPRINT.MRK");
        WriteOnCard("MISC/OTHER.MRK");
        WriteOnCard("MISC/README");
        WriteOnCard("MISC/ends with a dot.");
        WriteOnCard("MISC/2026.12.30 Anna and Bob");
        WriteOnCard("MISC/a.veryveryverylongend");
        WriteOnCard("MISC/v1.5 (2)");
        File.Create(Path.Combine(_cardDir, "MISC", "EMPTY.CTG")).Dispose();
        WriteOnCard("DCIM/MVI_0002.MP4");
        WriteOnCard("PRIVATE/clip.mp4");
        WriteOnCard("PRIVATE/ONE.THM");
        WriteOnCard("PRIVATE/TWO.THM");
        WriteOnCard("PRIVATE/THREE.THM");
        WriteOnCard("PRIVATE/MEMO.WAV");
        File.WriteAllText(Path.Combine(_backupDir, "notes.txt"), "Only the card matters");

        VerificationSummary summary = await VerifyAsync(FilterPreset.PhotosOnly);

        Assert.Equal(OverallSafetyStatus.NotFullyChecked, summary.SafetyStatus);
        Assert.Equal(
            [new(".mp4", 2), new(".wav", 1), new(".thm", 3), new("", 5), new(".ctg", 2), new(".mrk", 2)],
            summary.SkippedFileTypes);
    }

    [Theory]
    [InlineData("MVI_0002.MP4", VerificationMode.SuperFast, OverallSafetyStatus.NotFullyChecked)]
    [InlineData("MVI_0002.MP4", VerificationMode.Quick, OverallSafetyStatus.NotFullyChecked)]
    [InlineData("MVI_0002.MP4", VerificationMode.Deep, OverallSafetyStatus.NotFullyChecked)]
    [InlineData("MVI_0002.MP4", VerificationMode.Full, OverallSafetyStatus.NotFullyChecked)]
    [InlineData("MEMO.WAV", VerificationMode.Quick, OverallSafetyStatus.NotFullyChecked)]
    [InlineData("MEMO.MP3", VerificationMode.Quick, OverallSafetyStatus.NotFullyChecked)]
    [InlineData("INDEX.CTG", VerificationMode.Quick, OverallSafetyStatus.SafeToFormat)]
    [InlineData("MVI_0002.THM", VerificationMode.Quick, OverallSafetyStatus.SafeToFormat)]
    public async Task BackedUpCardWithALeftOutFile_IsSafeOnlyIfThatFileIsNoMedia(
        string name,
        VerificationMode mode,
        OverallSafetyStatus expected)
    {
        WriteOnCardAndBackup("IMG_0001.JPG");
        WriteOnCard(name);

        Assert.Equal(expected, (await VerifyAsync(FilterPreset.PhotosOnly, mode)).SafetyStatus);
    }

    [Fact]
    public async Task MissingPhoto_StaysUnsafeWhenVideosAreLeftOut()
    {
        WriteOnCard("IMG_0001.JPG");
        WriteOnCard("MVI_0002.MP4");

        VerificationSummary summary = await VerifyAsync(FilterPreset.PhotosOnly);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
    }

    [Fact]
    public async Task CardWithOnlyLeftOutFiles_StillCountsThem()
    {
        WriteOnCard("MVI_0002.MP4");

        VerificationSummary summary = await VerifyAsync(FilterPreset.PhotosOnly);

        Assert.Equal(OverallSafetyStatus.NoMediaFound, summary.SafetyStatus);
        Assert.Equal([new(".mp4", 1)], summary.SkippedFileTypes);
    }

    // The README is the second list that a removed type has to disappear from.
    [Fact]
    public void FormatsInTheReadme_AreTheOnesThatAreChecked()
    {
        string readme = File.ReadAllText(FindReadme());
        int start = readme.IndexOf("## Supported Camera & Media Formats", StringComparison.Ordinal);
        string section = readme[start..readme.IndexOf("---", start, StringComparison.Ordinal)];
        string[] extensions = Regex.Matches(section, @"`(\.\w+)`").Select(match => match.Groups[1].Value).ToArray();

        Assert.Equal(extensions.Order(), FilterPreset.AllCameraMediaWithSidecars.Extensions.Order());
        Assert.All(
            extensions,
            extension => Assert.NotEqual(
                MediaCategory.Other,
                MediaFileTypes.GetCategory(extension.ToUpperInvariant())));
    }

    public void Dispose()
    {
        Directory.Delete(_rootDir, recursive: true);
    }

    private static string FindReadme()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "README.md")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder!.FullName, "README.md");
    }

    private void WriteOnCardAndBackup(string relativePath)
    {
        string backupPath = Path.Combine(_backupDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        File.Copy(WriteOnCard(relativePath), backupPath);
    }

    private string WriteOnCard(string relativePath)
    {
        string path = Path.Combine(_cardDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"Content of {relativePath}");
        return path;
    }

    private async Task<VerificationSummary> VerifyAsync(
        FilterPreset preset,
        VerificationMode mode = VerificationMode.Quick)
    {
        (VerificationSummary summary, _) = await new MultiDestinationVerifier().VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", _backupDir)],
            mode,
            preset);
        return summary;
    }
}
