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

    private static BackupDestination Create(string id, string path) => new(id, path.Split('/', '\\')[^1], path);
}
