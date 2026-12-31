using System;
using System.IO;
using ParityProof.Engine.IO;
using ParityProof.Platform.Diagnostics;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class VolumeIdentifierTests : IDisposable
{
    private static readonly string[] _mounts =
    [
        "30 1 8:2 / / rw,relatime shared:1 - ext4 /dev/sda2 rw",
        "36 30 0:25 / /run rw,nosuid shared:5 - tmpfs tmpfs rw,size=3268816k",
        "90 36 8:17 / /run/media/user/Studio\\040SSD rw,nosuid shared:60 master:2 - exfat /dev/sdb1 rw",
        "91 30 0:52 / /mnt/nas rw - nfs4 nas:/volume1/photos rw",
        "92 30 8:33 / /mnt/covered rw - ext4 /dev/sdc1 rw",
        "93 30 8:49 / /mnt/covered rw - ext4 /dev/sdd1 rw",
        "broken line"
    ];

    private readonly string _rootDir = Directory.CreateTempSubdirectory("ParityProof_Volumes_").FullName;

    [Theory]
    [InlineData("/run/media/user/Studio SSD", "/dev/sdb1")]
    [InlineData("/run/media/user/Studio SSD/Photos/2026", "/dev/sdb1")]
    [InlineData("/run/media/user/Studio SSD 2", "tmpfs")]
    [InlineData("/home/user/Photos", "/dev/sda2")]
    [InlineData("/mnt/nas/Photos", "nas:/volume1/photos")]
    [InlineData("/mnt/covered", "/dev/sdd1")]
    [InlineData("/mnt/not mounted", "/dev/sda2")]
    public void LinuxDevice_IsTheOneOfTheClosestMount(string path, string expected) =>
        Assert.Equal(expected, VolumeIdentifier.FindLinuxDevice(path, _mounts));

    [LinuxFact]
    public void LinuxId_IsTheNameOfTheLinkToTheDevice()
    {
        string devices = Directory.CreateDirectory(Path.Combine(_rootDir, "dev")).FullName;
        string ids = Directory.CreateDirectory(Path.Combine(devices, "by-uuid")).FullName;
        foreach (string name in new[] { "sdb1", "dm-0", "loop0" })
        {
            File.WriteAllText(Path.Combine(devices, name), string.Empty);
        }

        File.CreateSymbolicLink(Path.Combine(devices, "luks-photos"), "dm-0");
        File.CreateSymbolicLink(Path.Combine(ids, "8202-B53A"), "../sdb1");
        File.CreateSymbolicLink(Path.Combine(ids, "8f4452b2"), "../dm-0");

        Assert.Equal("8202-B53A", VolumeIdentifier.FindLinuxId(Path.Combine(devices, "sdb1"), ids));
        Assert.Equal("8f4452b2", VolumeIdentifier.FindLinuxId(Path.Combine(devices, "luks-photos"), ids));
        Assert.Null(VolumeIdentifier.FindLinuxId(Path.Combine(devices, "loop0"), ids));
        Assert.Null(VolumeIdentifier.FindLinuxId(Path.Combine(devices, "gone"), ids));
        Assert.Null(VolumeIdentifier.FindLinuxId("nas:/volume1/photos", ids));
        Assert.Null(VolumeIdentifier.FindLinuxId("tmpfs", ids));
        Assert.Null(VolumeIdentifier.FindLinuxId(Path.Combine(devices, "sdb1"), Path.Combine(_rootDir, "no ids")));
    }

    [Theory]
    [InlineData("14000000" + "0102030405060708090A0B0C0D0E0F10", "01020304-0506-0708-090A-0B0C0D0E0F10")]
    [InlineData("14000000" + "00000000000000000000000000000000", null)]
    [InlineData("04000000" + "0102030405060708090A0B0C0D0E0F10", null)]
    [InlineData("14000000", null)]
    public void MacUuid_IsReadFromWhatTheSystemReturns(string result, string? expected) =>
        Assert.Equal(expected, VolumeIdentifier.ReadMacUuid(Convert.FromHexString(result)));

    [Theory]
    [InlineData(0x8202B53Au, "8202-B53A")]
    [InlineData(0x000A0001u, "000A-0001")]
    [InlineData(0u, null)]
    public void WindowsSerial_IsWrittenAsWindowsShowsIt(uint serial, string? expected) =>
        Assert.Equal(expected, VolumeIdentifier.FormatWindowsSerial(serial));

    // Which ID this computer has is not known here, and a container can have none.
    [Fact]
    public void FoldersOnTheSameDrive_HaveTheSameId()
    {
        VolumeIdentifier identifier = new();
        string child = Directory.CreateDirectory(Path.Combine(_rootDir, "child")).FullName;

        BackupFolder folder = BackupFolder.Read(_rootDir, identifier);

        Assert.Equal(folder.VolumeId, BackupFolder.Read(child, identifier).VolumeId);
        Assert.NotEqual(string.Empty, folder.VolumeId);
        Assert.True(folder.IsConnected);
        Assert.True(folder.TotalBytes > 0);
        Assert.InRange(folder.FreeBytes, 0, folder.TotalBytes);
    }

    [Fact]
    public void MissingFolder_IsNotConnected() => Assert.Equal(
        BackupFolder.NotConnected,
        BackupFolder.Read(Path.Combine(_rootDir, "gone"), new VolumeIdentifier()));

    public void Dispose() => Directory.Delete(_rootDir, recursive: true);
}
