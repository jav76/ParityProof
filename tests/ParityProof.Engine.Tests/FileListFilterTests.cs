using System.Collections.Generic;
using System.Linq;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class FileListFilterTests
{
    private static readonly MediaItemViewModel[] Card =
    [
        CreateFile("DCIM/100/IMG_1.CR3", MediaStatus.Verified, MediaStatus.Verified),
        CreateFile("DCIM/100/IMG_2.CR3", MediaStatus.Verified, MediaStatus.Missing),
        CreateFile("DCIM/100/IMG_3.CR3", MediaStatus.Missing, MediaStatus.Missing),
        CreateFile("DCIM/100/MVI_4.MP4", MediaStatus.Verified, MediaStatus.Corrupt),
        CreateFile("DCIM/101/IMG_5.CR3", MediaStatus.Verified, MediaStatus.Verified),
        CreateFile("DCIM/101/IMG_6.CR3", MediaStatus.Missing, MediaStatus.Missing),
        CreateFile("DCIM/101/MVI_7.MP4", MediaStatus.Corrupt, MediaStatus.Verified),
        CreateFile("DCIM/101/IMG_8.CR3", MediaStatus.Missing, MediaStatus.Verified)
    ];

    [Fact]
    public void NoConditions_ListsEveryFileWithProblemsFirst()
    {
        Assert.Equal(
            ["MVI_4.MP4", "MVI_7.MP4", "IMG_3.CR3", "IMG_6.CR3", "IMG_2.CR3", "IMG_8.CR3", "IMG_1.CR3", "IMG_5.CR3"],
            Apply(new FileListFilter()));
    }

    [Theory]
    [InlineData(MediaStatus.Pending, MediaStatus.Pending)]
    [InlineData(MediaStatus.Pending, MediaStatus.Verified)]
    [InlineData((MediaStatus)99, MediaStatus.Verified)]
    [InlineData((MediaStatus)99, (MediaStatus)99)]
    public void FileWithoutAResult_IsListedBeforeVerifiedFiles(MediaStatus first, MediaStatus second)
    {
        MediaItemViewModel[] card =
        [
            CreateFile("IMG_1.CR3", MediaStatus.Verified, MediaStatus.Verified),
            CreateFile("IMG_2.CR3", first, second),
            CreateFile("IMG_3.CR3")
        ];

        Assert.Equal("IMG_1.CR3", new FileListFilter().Apply(card).Last().FileName);
    }

    [Theory]
    [InlineData(null, "", new[] { "MVI_4.MP4", "IMG_3.CR3", "IMG_6.CR3", "IMG_2.CR3", "IMG_5.CR3" })]
    [InlineData(StatusKind.Missing, "", new[] { "IMG_3.CR3", "IMG_6.CR3" })]
    [InlineData(StatusKind.Corrupt, "", new[] { "MVI_4.MP4" })]
    [InlineData(StatusKind.Partial, "", new[] { "IMG_2.CR3" })]
    [InlineData(StatusKind.Verified, "", new[] { "IMG_5.CR3" })]
    [InlineData(null, "/101/", new[] { "IMG_6.CR3", "IMG_5.CR3" })]
    [InlineData(null, "mvi", new[] { "MVI_4.MP4" })]
    [InlineData(StatusKind.Missing, "/101/", new[] { "IMG_6.CR3" })]
    [InlineData(StatusKind.Partial, "/101/", new string[0])]
    public void RangeStatusAndText_MustAllMatch(StatusKind? status, string text, string[] expected)
    {
        // The second to the sixth file.
        FileListFilter filter = new(new ParityMapRange(1, 5), status, text);

        Assert.Equal(expected, Apply(filter));
    }

    [Theory]
    [InlineData(null, "mvi", new[] { "MVI_4.MP4", "MVI_7.MP4" })]
    [InlineData(StatusKind.Verified, "", new[] { "IMG_1.CR3", "IMG_5.CR3" })]
    [InlineData(StatusKind.Partial, "/101/", new[] { "IMG_8.CR3" })]
    public void StatusAndText_ApplyToTheWholeCardWithoutARange(StatusKind? status, string text, string[] expected)
    {
        Assert.Equal(expected, Apply(new FileListFilter(Status: status, Text: text)));
    }

    private static IEnumerable<string> Apply(FileListFilter filter) => filter.Apply(Card).Select(file => file.FileName);

    private static MediaItemViewModel CreateFile(string path, params MediaStatus[] statuses) => new(new VerificationResultItem(
        new MediaFile(path, "/card/" + path, 1, default, MediaCategory.PhotoRaw),
        statuses
            .Select((status, index) => new FileMatchStatus($"backup {index}", "/backup", status))
            .ToDictionary(status => status.DestinationId)));
}
