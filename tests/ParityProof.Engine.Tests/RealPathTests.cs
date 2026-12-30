using System;
using System.IO;
using ParityProof.Engine.IO;

namespace ParityProof.Engine.Tests;

public sealed class RealPathTests : IDisposable
{
    private const int LINKS_IN_CHAIN = 10;

    private readonly string _rootDir;

    public RealPathTests()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ParityProof_RealPath_" + Guid.NewGuid().ToString("N"));
        _rootDir = RealPath.Resolve(Directory.CreateDirectory(tempDir).FullName);
    }

    [Fact]
    public void PathInAnotherCase_GetsTheNameOnTheDrive()
    {
        Directory.CreateDirectory(Path.Combine(_rootDir, "Import", "Card"));

        Assert.Equal(
            Path.Combine(_rootDir, "Import", "Card"),
            RealPath.Resolve(Path.Combine(_rootDir, "IMPORT", "card")));
    }

    [LinuxFact]
    public void NamesThatDifferOnlyInCase_StayApart()
    {
        foreach (string name in new[] { "card", "Card", "CARD" })
        {
            Directory.CreateDirectory(Path.Combine(_rootDir, name));
        }

        foreach (string name in new[] { "card", "Card", "CARD" })
        {
            Assert.Equal(Path.Combine(_rootDir, name), RealPath.Resolve(Path.Combine(_rootDir, name)));
        }
    }

    [SymlinkFact]
    public void ChainOfLinks_IsFollowedToTheEnd()
    {
        string target = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        string link = target;
        for (int i = 0; i < LINKS_IN_CHAIN; i++)
        {
            string nextLink = Path.Combine(_rootDir, $"link-{i}");
            Directory.CreateSymbolicLink(nextLink, link);
            link = nextLink;
        }

        Assert.Equal(target, RealPath.Resolve(link));
    }

    [SymlinkFact]
    public void LinkThatPointsToItself_DoesNotHang()
    {
        string link = Path.Combine(_rootDir, "loop");
        Directory.CreateSymbolicLink(link, link);

        Assert.Equal(link, RealPath.Resolve(link));
    }

    [SymlinkFact]
    public void LinkThatGoesUp_LeadsToAPlainPath()
    {
        string target = Directory.CreateDirectory(Path.Combine(_rootDir, "library", "card")).FullName;
        Directory.CreateDirectory(Path.Combine(_rootDir, "library", "deep"));
        Directory.CreateSymbolicLink(Path.Combine(_rootDir, "hop"), Path.Combine(_rootDir, "library", "deep"));
        string link = Path.Combine(_rootDir, "link");
        Directory.CreateSymbolicLink(link, Path.Combine("hop", ".", "..", "card"));

        Assert.Equal(target, RealPath.Resolve(link));
    }

    [Fact]
    public void MissingFolder_KeepsItsPath()
    {
        string path = Path.Combine(_rootDir, "unplugged", "DCIM");

        Assert.Equal(path, RealPath.Resolve(path + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData("card", true)]
    [InlineData("card/DCIM", true)]
    [InlineData("card/..DCIM", true)]
    [InlineData("card 2", false)]
    [InlineData("..card", false)]
    [InlineData(".", false)]
    public void IsSameOrInside_ComparesWholeNames(string path, bool isInside)
    {
        Assert.Equal(
            isInside,
            RealPath.IsSameOrInside(Path.GetFullPath(path, _rootDir), Path.Combine(_rootDir, "card")));
    }

    public void Dispose() => Directory.Delete(_rootDir, recursive: true);
}
