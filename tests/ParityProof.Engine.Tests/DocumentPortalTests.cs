using System;
using System.IO;
using ParityProof.Engine.IO;

namespace ParityProof.Engine.Tests;

public sealed class DocumentPortalTests : IDisposable
{
    private const string PORTAL_FOLDER = "/run/user/1000/doc/a1b2c3d4/DCIM";

    private readonly string _rootDir = Directory.CreateTempSubdirectory("ParityProof_DocumentPortal_").FullName;

    [LinuxTheory]
    [InlineData(PORTAL_FOLDER, true)]
    [InlineData(" " + PORTAL_FOLDER + "/ ", true)]
    [InlineData("/run/user/0/doc", true)]
    [InlineData("/run/flatpak/doc/a1b2c3d4/DCIM", true)]
    [InlineData("/media/../run/user/1000/doc/a1b2c3d4", true)]
    [InlineData("/run/user/1000/doc/../gvfs/smb-share", false)]
    [InlineData("/run/user/1000/documents", false)]
    [InlineData("/run/user/doc", false)]
    [InlineData("/run/media/user/doc", false)]
    [InlineData("/home/run/user/1000/doc", false)]
    public void Contains_LooksAtWholeFolderNames(string path, bool expected)
    {
        Assert.Equal(expected, DocumentPortal.Contains(path));
    }

    [LinuxFact]
    public void Contains_FollowsLinksAnywhereInThePath()
    {
        string link = Path.Combine(_rootDir, "card");
        string linkToLink = Path.Combine(_rootDir, "shortcut");
        Directory.CreateSymbolicLink(link, "/run/user/1000/doc/a1b2c3d4");
        Directory.CreateSymbolicLink(linkToLink, link);

        Assert.True(DocumentPortal.Contains(link));
        Assert.True(DocumentPortal.Contains(Path.Combine(linkToLink, "DCIM", "100CANON")));
        Assert.False(DocumentPortal.Contains(_rootDir));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("/run/user/1000/doc\0")]
    [InlineData(@"C:\run\user\1000\doc")]
    public void Contains_IsFalseForAnythingThatCannotBeAPortalFolder(string? path)
    {
        Assert.False(DocumentPortal.Contains(path));
    }

    public void Dispose() => Directory.Delete(_rootDir, recursive: true);
}
