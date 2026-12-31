using System.Collections.Generic;
using System.Linq;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class ParityMapTextTests
{
    [Theory]
    [InlineData("frames 4660 to 4783", "100EOSR5/IMG_4660.CR3", "100EOSR5/IMG_4700.CR3", "100EOSR5/MVI_4783.MP4")]
    [InlineData("frames 9999 in 100EOSR5 to 0001 in 101EOSR5", "DCIM/100EOSR5/IMG_9999.CR3", "DCIM/101EOSR5/IMG_0001.CR3")]
    [InlineData("frames 0001 in 100EOSR5 to 0001 in 101EOSR5", "100EOSR5/IMG_0001.CR3", "101EOSR5/IMG_0001.CR3")]
    [InlineData("frames 0001 in the top folder to 0001 in A", "IMG_0001.CR3", "A/IMG_0001.CR3")]
    [InlineData("frames 0001 in Card A/DCIM/100CANON to 0001 in Card B/DCIM/100CANON", "Card A/DCIM/100CANON/IMG_0001.CR3", "Card B/DCIM/100CANON/IMG_0001.CR3")]
    [InlineData("frames 0051 in A/100CANON to 0021 in B/100CANON", "Card/A/100CANON/IMG_0051.CR3", "Card/B/100CANON/IMG_0021.CR3")]
    [InlineData("frames 0001 in 100CANON to 0001 in DCIM/100CANON", "100CANON/IMG_0001.CR3", "DCIM/100CANON/IMG_0001.CR3")]
    [InlineData("notes.txt in A/Misc to notes.txt in B/Misc", "A/Misc/notes.txt", "B/Misc/notes.txt")]
    [InlineData("frame 0001", "100EOSR5/IMG_0001.CR3", "100EOSR5/IMG_0001.JPG")]
    [InlineData("IMG_0001.CR3", "100EOSR5/IMG_0001.CR3")]
    [InlineData("IMG_0001.CR3 to notes.txt", "100EOSR5/IMG_0001.CR3", "100EOSR5/notes.txt")]
    public void Files_AreNamedByTheirFrames(string expected, params string[] paths)
    {
        ParityMap map = ParityStripTests.CreateMap(paths.Select(path => (path, new[] { MediaStatus.Verified })), 1);

        Assert.Equal(expected, ParityMapText.DescribeFiles(map, new ParityMapRange(0, paths.Length)));
    }

    [Fact]
    public void Counts_NameEveryStatusThatHasFiles()
    {
        ParityMapCell[] cells = [new(0, 2, 0, 1, 0), new(3, 3, 4, 0, 5)];

        Assert.Equal("5 verified, 4 missing, 1 corrupt, 5 not checked", ParityMapText.DescribeCounts(cells));
        Assert.Equal("4 missing", ParityMapText.DescribeCounts([new ParityMapCell(0, 0, 4, 0, 0)]));
        Assert.Equal($"{1169:N0} verified", ParityMapText.DescribeCounts([new ParityMapCell(0, 1169, 0, 0, 0)]));
        Assert.Equal("no files", ParityMapText.DescribeCounts(new List<ParityMapCell>()));
    }
}
