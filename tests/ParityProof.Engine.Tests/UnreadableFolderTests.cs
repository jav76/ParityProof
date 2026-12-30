using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Matching;

namespace ParityProof.Engine.Tests;

/// <summary>
/// A damaged or protected folder on the card hides its photos. The check must say so instead of calling the card safe.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class UnreadableFolderTests : IDisposable
{
    private const UnixFileMode NO_ACCESS = UnixFileMode.None;

    // The names in the folder can be listed, but nothing about the files can be looked up.
    private const UnixFileMode NAMES_ONLY = UnixFileMode.UserRead;

    private const UnixFileMode FULL_ACCESS =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _rootDir;
    private readonly string _cardDir;
    private readonly string _backupDir;
    private readonly List<string> _restrictedFolders = [];

    public UnreadableFolderTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_Unreadable_" + Guid.NewGuid().ToString("N"));
        _cardDir = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        _backupDir = Directory.CreateDirectory(Path.Combine(_rootDir, "backup")).FullName;
    }

    [FolderPermissionTheory]
    [InlineData(VerificationMode.SuperFast, NO_ACCESS)]
    [InlineData(VerificationMode.Quick, NO_ACCESS)]
    [InlineData(VerificationMode.Deep, NO_ACCESS)]
    [InlineData(VerificationMode.Full, NO_ACCESS)]
    [InlineData(VerificationMode.SuperFast, NAMES_ONLY)]
    [InlineData(VerificationMode.Quick, NAMES_ONLY)]
    [InlineData(VerificationMode.Deep, NAMES_ONLY)]
    [InlineData(VerificationMode.Full, NAMES_ONLY)]
    public async Task UnreadableFolderOnTheCard_IsUnsafeAndNamed(VerificationMode mode, UnixFileMode access)
    {
        WritePhotoOnCardAndBackup("DCIM/100/IMG_0001.JPG");
        WritePhotoOnCardAndBackup("DCIM/101/IMG_0002.JPG");
        WritePhotoOnCardAndBackup("DCIM/102/IMG_0003.JPG");
        Restrict(Path.Combine(_cardDir, "DCIM", "102"), access);
        Restrict(Path.Combine(_cardDir, "DCIM", "101"), access);

        VerificationSummary summary = await VerifyAsync(mode);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(["DCIM/101", "DCIM/102"], summary.UnreadableFolders);
        Assert.Equal(1, summary.FullyVerifiedFiles);
        Assert.Equal(1, summary.TotalFiles);
    }

    // Both drives can drop out together, for example with the hub they are plugged into.
    [FolderPermissionTheory]
    [InlineData(VerificationMode.SuperFast)]
    [InlineData(VerificationMode.Quick)]
    public async Task FilesThatCannotBeLookedUpOnEitherSide_AreNotAMatch(VerificationMode mode)
    {
        WritePhotoOnCardAndBackup("IMG_0001.JPG");
        Restrict(_cardDir, NAMES_ONLY);
        Restrict(_backupDir, NAMES_ONLY);

        VerificationSummary summary = await VerifyAsync(mode);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(["."], summary.UnreadableFolders);
    }

    [FolderPermissionTheory]
    [InlineData(NO_ACCESS)]
    [InlineData(NAMES_ONLY)]
    public async Task CardThatCannotBeReadAtAll_IsNotReportedAsEmpty(UnixFileMode access)
    {
        WritePhotoOnCardAndBackup("IMG_0001.JPG");
        Restrict(_cardDir, access);

        VerificationSummary summary = await VerifyAsync(VerificationMode.Quick);

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Equal(["."], summary.UnreadableFolders);
    }

    [FolderPermissionTheory]
    [InlineData("backup/private")]
    [InlineData("card/lost+found")]
    [InlineData("card/disk/lost+found")]
    [InlineData("card/WindowsImageBackup")]
    [InlineData("card/.Trashes")]
    [InlineData("card/System Volume Information")]
    public async Task UnreadableFolderThatHoldsNoCardPhotos_DoesNotMatter(string folder)
    {
        WritePhotoOnCardAndBackup("IMG_0001.JPG");
        Restrict(Directory.CreateDirectory(Path.Combine(_rootDir, folder)).FullName, NO_ACCESS);

        VerificationSummary summary = await VerifyAsync(VerificationMode.Quick);

        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
        Assert.Empty(summary.UnreadableFolders);
    }

    [FolderPermissionTheory]
    [InlineData(VerificationMode.SuperFast)]
    [InlineData(VerificationMode.Quick)]
    [InlineData(VerificationMode.Deep)]
    [InlineData(VerificationMode.Full)]
    public async Task FolderThatVanishesDuringTheScan_IsUnsafe(VerificationMode mode)
    {
        WritePhotoOnCardAndBackup("IMG_0001.JPG");
        WritePhoto(_cardDir, "DCIM/IMG_0002.JPG");
        string folder = Path.Combine(_cardDir, "DCIM");
        bool isGone = false;

        VerificationSummary summary = await VerifyAsync(mode, new CallbackProgress(report =>
        {
            if (!isGone && report.ProcessedFiles > 0 && report.Phase.StartsWith("Scanning Source", StringComparison.Ordinal))
            {
                isGone = true;
                Directory.Move(folder, Path.Combine(_rootDir, "gone"));
            }
        }));

        Assert.True(isGone);
        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
    }

    // Such a path is longer than the system allows, which .NET reports with an error that is not an I/O error.
    [LinuxFact]
    public async Task FolderThatIsTooDeep_IsUnsafeInsteadOfHanging()
    {
        WritePhotoOnCardAndBackup("IMG_0001.JPG");
        string name = new('d', 200);
        string top = Path.Combine(_cardDir, name);
        Directory.CreateDirectory(top);
        for (int depth = 0; depth < 25; depth++)
        {
            string outer = Directory.CreateDirectory(Path.Combine(_rootDir, "outer")).FullName;
            Directory.Move(top, Path.Combine(outer, name));
            Directory.Move(outer, top);
        }

        VerificationSummary summary = await VerifyAsync(VerificationMode.Quick).WaitAsync(TimeSpan.FromSeconds(30));

        // The clean-up cannot delete a path this long either, so the folders are taken apart from the top.
        for (string inner = Path.Combine(top, name); Directory.Exists(inner);)
        {
            string rest = Path.Combine(_rootDir, "rest");
            Directory.Move(inner, rest);
            Directory.Delete(top);
            Directory.Move(rest, top);
        }

        Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
        Assert.Single(summary.UnreadableFolders);
    }

    [Theory]
    [InlineData(VerificationMode.SuperFast)]
    [InlineData(VerificationMode.Quick)]
    public async Task EmptyFiles_AreStillChecked(VerificationMode mode)
    {
        File.WriteAllBytes(Path.Combine(_cardDir, "EMPTY.JPG"), []);
        File.WriteAllBytes(Path.Combine(_backupDir, "EMPTY.JPG"), []);

        VerificationSummary summary = await VerifyAsync(mode);

        Assert.Equal(1, summary.TotalFiles);
        Assert.Equal(OverallSafetyStatus.SafeToFormat, summary.SafetyStatus);
    }

    public void Dispose()
    {
        foreach (string folder in _restrictedFolders)
        {
            File.SetUnixFileMode(folder, FULL_ACCESS);
        }

        Directory.Delete(_rootDir, recursive: true);
    }

    private async Task<VerificationSummary> VerifyAsync(
        VerificationMode mode,
        IProgress<VerificationProgress>? progress = null) =>
        (await new MultiDestinationVerifier().VerifyAsync(
            _cardDir,
            [new BackupDestination("ssd", "SSD", _backupDir)],
            mode,
            FilterPreset.PhotosOnly,
            progress)).Summary;

    private void Restrict(string folder, UnixFileMode access)
    {
        _restrictedFolders.Add(folder);
        File.SetUnixFileMode(folder, access);
    }

    private void WritePhotoOnCardAndBackup(string relativePath) =>
        File.Copy(WritePhoto(_cardDir, relativePath), Path.Combine(_backupDir, Path.GetFileName(relativePath)));

    private static string WritePhoto(string root, string relativePath)
    {
        string path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] content = new byte[4096];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }

    private sealed class CallbackProgress(Action<VerificationProgress> onReport) : IProgress<VerificationProgress>
    {
        private readonly object _lock = new();

        public void Report(VerificationProgress value)
        {
            lock (_lock)
            {
                onReport(value);
            }
        }
    }
}
