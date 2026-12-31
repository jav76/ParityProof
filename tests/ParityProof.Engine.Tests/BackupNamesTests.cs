using System.Linq;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class BackupNamesTests
{
    [Theory]
    [InlineData("/media/Samsung T7/Photos", "/media/Studio NAS/Archive", "Photos", "Archive")]
    [InlineData("/media/Samsung T7/Photos", "/media/Studio NAS/Photos", "Samsung T7/Photos", "Studio NAS/Photos")]
    [InlineData("/media/Samsung T7/Photos", "/media/Studio NAS/photos", "Samsung T7/Photos", "Studio NAS/photos")]
    [InlineData("/media/T7/2026/Photos", "/media/T5/2026/Photos", "T7/2026/Photos", "T5/2026/Photos")]
    [InlineData("/Photos", "/media/Photos", "Photos", "media/Photos")]
    [InlineData(@"C:\Photos", @"D:\Photos", "C:/Photos", "D:/Photos")]
    public void MakeDistinct_AddsParentFoldersOnlyWhenNeeded(
        string firstPath,
        string secondPath,
        string expectedFirst,
        string expectedSecond)
    {
        BackupDestination[] backups = [Create("dest_1", firstPath), Create("dest_2", secondPath)];

        Assert.Equal(
            [("dest_1", expectedFirst), ("dest_2", expectedSecond)],
            BackupNames.MakeDistinct(backups).Select(backup => (backup.Id, backup.Name)));
    }

    [Fact]
    public void MakeDistinct_KeepsTheOrderAndTheOtherNames()
    {
        BackupDestination[] backups =
        [
            Create("dest_1", "/media/T7/Photos"),
            Create("dest_2", "/media/Travel drive"),
            Create("dest_3", "/media/T5/Photos"),
            Create("dest_4", "/mnt/T5/Photos")
        ];

        Assert.Equal(
            ["media/T7/Photos", "Travel drive", "media/T5/Photos", "mnt/T5/Photos"],
            BackupNames.MakeDistinct(backups).Select(backup => backup.Name));
    }

    [Fact]
    public void MakeDistinct_KeepsNamesTheUserChose()
    {
        BackupDestination[] backups =
        [
            Create("dest_1", "/media/T7/Photos") with { Name = "Archive" },
            Create("dest_2", "/media/T5/Photos") with { Name = "archive" },
            Create("dest_3", "/media/T3/Archive"),
            Create("dest_4", "/media/T1/Photos") with { Name = "T3/Archive" }
        ];

        Assert.Equal(
            [
                "Archive (T7/Photos)",
                "archive (T5/Photos)",
                "Archive (/media/T3/Archive)",
                "T3/Archive (/media/T1/Photos)"
            ],
            BackupNames.MakeDistinct(backups).Select(backup => backup.Name));
    }

    [Theory]
    [InlineData(1, "My Passport/Photos", "M…/…", "My Passport1/Photos")]
    [InlineData(3, "My Passport1/Photos", "My …1/P…", "My Passport/Photos")]
    [InlineData(1, "Wedding Backup", "W…p", "Wedding Backup 2")]
    [InlineData(1, "Wedding Backup 2", "W…p 2", "Wedding Backup")]
    [InlineData(1, "Samsung T7 1", "S…1", "Samsung T7 11")]
    [InlineData(1, "Samsung T7 11", "S…11", "Samsung T7 1")]
    [InlineData(1, "Backup drive A 2025", "B…A…5", "Backup drive A 2026", "Backup drive B 2025", "Backup drive B 2026")]
    [InlineData(1, "Trip \U0001F4F7 1", "T…\U0001F4F7…", "Trip \U0001F4F8 1")]
    [InlineData(1, "Trip e\u0301 1", "T…e\u0301…", "Trip e 1")]
    [InlineData(1, "Studio NAS", "S…", "Travel")]
    [InlineData(16, "Wedding Backup 2", "Wedding Backup 2", "Wedding Backup 1")]
    public void Shorten_KeepsWhatTellsTheNamesApart(int context, string name, string expected, params string[] otherNames) =>
        Assert.Equal(expected, BackupNames.Shorten(name, otherNames, context));

    private static BackupDestination Create(string id, string path) => new(id, path.Split('/', '\\')[^1], path);
}
