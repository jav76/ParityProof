using System;
using System.Collections.Generic;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MediaItemViewModelTests
{
    [Fact]
    public void ChecksumFingerprints_FormattedCorrectly_WhenHashesPresent()
    {
        MediaFile source = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw,
            HeadHash: 0x123456789ABCDEF0,
            TailHash: 0x0FEDCBA987654321,
            DeepHash: 0xAABBCCDDEEFF0011,
            FullHash: 0x1122334455667788);

        Dictionary<string, FileMatchStatus> destStatuses = new();
        VerificationResultItem resultItem = new(source, destStatuses);
        MediaItemViewModel vm = new(resultItem);

        Assert.Equal("0x123456789ABCDEF0", vm.HeadHashHex);
        Assert.Equal("0x0FEDCBA987654321", vm.TailHashHex);
        Assert.Equal("0xAABBCCDDEEFF0011", vm.DeepHashHex);
        Assert.Equal("0x1122334455667788", vm.FullHashHex);
        Assert.True(vm.HasDeepHash);
        Assert.True(vm.HasFullHash);
    }

    [Fact]
    public void ChecksumFingerprints_ReturnsNone_WhenHashesNull()
    {
        MediaFile source = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw);

        Dictionary<string, FileMatchStatus> destStatuses = new();
        VerificationResultItem resultItem = new(source, destStatuses);
        MediaItemViewModel vm = new(resultItem);

        Assert.Equal("None", vm.HeadHashHex);
        Assert.Equal("None", vm.TailHashHex);
        Assert.Equal("None", vm.DeepHashHex);
        Assert.Equal("None", vm.FullHashHex);
        Assert.False(vm.HasDeepHash);
        Assert.False(vm.HasFullHash);
    }

    [Fact]
    public void DestinationComparisons_GeneratesComparativeRows_WithMatchStatus()
    {
        ulong head = 0x1111222233334444;
        ulong tail = 0x5555666677778888;

        MediaFile source = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw,
            HeadHash: head,
            TailHash: tail);

        FileMatchStatus verifiedDest = new(
            DestinationId: "ssd_backup",
            DestinationRootPath: "/backup/ssd",
            Status: MediaStatus.Verified,
            MatchedFilePath: "/backup/ssd/IMG_0001.CR3",
            DestinationHeadHash: head,
            DestinationTailHash: tail);

        Dictionary<string, FileMatchStatus> destStatuses = new()
        {
            ["ssd_backup"] = verifiedDest
        };

        VerificationResultItem resultItem = new(source, destStatuses);
        MediaItemViewModel vm = new(resultItem);

        Assert.Single(vm.DestinationComparisons);
        DestinationComparisonViewModel comp = vm.DestinationComparisons[0];

        Assert.Equal("ssd_backup", comp.DestinationId);
        Assert.Equal(StatusKind.Verified, comp.StatusKind);
        Assert.True(comp.HasChecksums);
        Assert.Equal("/backup/ssd/IMG_0001.CR3", comp.MatchedFilePath);
        Assert.True(comp.HasMatchedFilePath);
        Assert.False(comp.HasFailureReason);

        Assert.Equal(2, comp.Rows.Count);

        HashComparisonRowViewModel headRow = comp.Rows[0];
        Assert.Equal("Head", headRow.ChunkName);
        Assert.Equal("0x1111222233334444", headRow.SourceHashHex);
        Assert.Equal("0x1111222233334444", headRow.DestinationHashHex);
        Assert.Equal(StatusKind.Verified, headRow.Result);
        Assert.Equal("Match", headRow.ResultText);
        Assert.True(headRow.IsMatch);
        Assert.False(headRow.IsMismatch);

        HashComparisonRowViewModel tailRow = comp.Rows[1];
        Assert.Equal("Tail", tailRow.ChunkName);
        Assert.True(tailRow.IsMatch);
    }

    [Fact]
    public void DestinationComparisons_FlagsMismatch_WhenHashesDiffer()
    {
        ulong srcHead = 0x1111222233334444;
        ulong srcTail = 0x5555666677778888;
        ulong corruptTail = 0x9999888877776666;

        MediaFile source = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw,
            HeadHash: srcHead,
            TailHash: srcTail);

        FileMatchStatus corruptDest = new(
            DestinationId: "ssd_corrupt",
            DestinationRootPath: "/backup/corrupt",
            Status: MediaStatus.Corrupt,
            MatchedFilePath: "/backup/corrupt/IMG_0001.CR3",
            FailureReason: "Checksum mismatch on head/tail chunks.",
            DestinationHeadHash: srcHead,
            DestinationTailHash: corruptTail);

        Dictionary<string, FileMatchStatus> destStatuses = new()
        {
            ["ssd_corrupt"] = corruptDest
        };

        VerificationResultItem resultItem = new(source, destStatuses);
        MediaItemViewModel vm = new(resultItem);

        DestinationComparisonViewModel comp = vm.DestinationComparisons[0];
        Assert.Equal(StatusKind.Corrupt, comp.StatusKind);
        Assert.True(comp.HasFailureReason);
        Assert.Equal("Checksum mismatch on head/tail chunks.", comp.FailureReason);

        HashComparisonRowViewModel headRow = comp.Rows[0];
        Assert.True(headRow.IsMatch);

        HashComparisonRowViewModel tailRow = comp.Rows[1];
        Assert.False(tailRow.IsMatch);
        Assert.True(tailRow.IsMismatch);
        Assert.Equal(StatusKind.Corrupt, tailRow.Result);
        Assert.Equal("Differs", tailRow.ResultText);
    }

    [Fact]
    public void DestinationComparisons_HandlesMissingDestination()
    {
        MediaFile source = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw,
            HeadHash: 0x1111222233334444,
            TailHash: 0x5555666677778888);

        FileMatchStatus missingDest = new(
            DestinationId: "nas_missing",
            DestinationRootPath: "/backup/nas",
            Status: MediaStatus.Missing);

        Dictionary<string, FileMatchStatus> destStatuses = new()
        {
            ["nas_missing"] = missingDest
        };

        VerificationResultItem resultItem = new(source, destStatuses);
        MediaItemViewModel vm = new(resultItem);

        DestinationComparisonViewModel comp = vm.DestinationComparisons[0];
        Assert.Equal(StatusKind.Missing, comp.StatusKind);
        Assert.False(comp.HasChecksums);
        Assert.False(comp.HasMatchedFilePath);

        HashComparisonRowViewModel headRow = comp.Rows[0];
        Assert.Equal(StatusKind.Missing, headRow.Result);
        Assert.Equal("Missing", headRow.ResultText);
        Assert.Equal("Missing", headRow.DestinationHashHex);
        Assert.False(headRow.IsMatch);
        Assert.False(headRow.IsMismatch);
    }

    [Theory]
    [InlineData(MediaCategory.PhotoRaw, "📷", "RAW Photo")]
    [InlineData(MediaCategory.PhotoStandard, "🖼️", "Standard Photo")]
    [InlineData(MediaCategory.Video, "🎬", "Video")]
    [InlineData(MediaCategory.Sidecar, "📄", "Metadata Sidecar")]
    [InlineData(MediaCategory.Other, "📁", "Other Media File")]
    public void CategoryProperties_ReturnExpectedVisualAttributes(
        MediaCategory category,
        string expectedGlyph,
        string expectedTooltip)
    {
        MediaFile source = new(
            RelativePath: "DCIM/test.file",
            FullPath: "/card/DCIM/test.file",
            FileLength: 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: category);

        VerificationResultItem item = new(source, new Dictionary<string, FileMatchStatus>());
        MediaItemViewModel vm = new(item);

        Assert.Equal(expectedGlyph, vm.CategoryGlyph);
        Assert.Equal(expectedTooltip, vm.CategoryTooltip);
    }

    [Theory]
    [InlineData(new[] { MediaStatus.Verified, MediaStatus.Verified }, "Verified")]
    [InlineData(new[] { MediaStatus.Verified, MediaStatus.Missing }, "Partial")]
    [InlineData(new[] { MediaStatus.Missing, MediaStatus.Missing }, "Missing")]
    [InlineData(new[] { MediaStatus.Corrupt, MediaStatus.Corrupt }, "Corrupt")]
    [InlineData(new[] { MediaStatus.Verified, MediaStatus.Corrupt }, "Corrupt")]
    [InlineData(new[] { MediaStatus.Corrupt, MediaStatus.Missing }, "Corrupt")]
    public void StatusText_FollowsEngineClassificationPrecedence(
        MediaStatus[] destinationStatuses,
        string expectedText)
    {
        MediaFile source = new(
            RelativePath: "DCIM/IMG_0001.CR3",
            FullPath: "/card/DCIM/IMG_0001.CR3",
            FileLength: 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw);

        Dictionary<string, FileMatchStatus> statuses = new();
        for (int index = 0; index < destinationStatuses.Length; index++)
        {
            string destinationId = $"dest_{index + 1}";
            statuses[destinationId] = new FileMatchStatus(destinationId, $"/backup{index}", destinationStatuses[index]);
        }

        VerificationResultItem item = new(source, statuses);
        MediaItemViewModel vm = new(item);

        Assert.Equal(expectedText, vm.StatusText);
        Assert.Equal(item.OverallStatus.ToString(), vm.StatusText);
        Assert.Equal(expectedText, vm.StatusKind.ToString());
    }

    [Fact]
    public void MainViewModel_ColumnVisibilityDefaults_AllTrue()
    {
        MainViewModel vm = TestViewModel.Create();

        Assert.True(vm.ShowTypeColumn);
        Assert.True(vm.ShowFileColumn);
        Assert.True(vm.ShowSizeColumn);
        Assert.True(vm.ShowStatusColumn);
        Assert.True(vm.ShowBackupColumns);
        Assert.True(vm.ShowFolderColumn);
    }

    [Fact]
    public void DuplicateFileItemViewModel_ExposesFullPathAndProperties()
    {
        MediaFile mediaFile = new(
            RelativePath: "Wedding/DSC00013.ARW",
            FullPath: "/mnt/nas/backups/Wedding/DSC00013.ARW",
            FileLength: 47 * 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw);

        DuplicateFileItem item = new(
            File: mediaFile,
            DestinationId: "truenas_primary",
            DestinationName: "truenas_primary",
            IsPrimary: false,
            RelativePath: "Wedding/DSC00013.ARW");

        DuplicateFileItemViewModel vm = new(item);

        Assert.Equal("/mnt/nas/backups/Wedding/DSC00013.ARW", vm.FullPath);
        Assert.Equal("Wedding/DSC00013.ARW", vm.RelativePath);
        Assert.Equal("truenas_primary", vm.DestinationName);
        Assert.Equal("Duplicate", vm.RoleText);
    }

    [Fact]
    public void DuplicateFileItemViewModel_RendersBackupCopy_WhenNotSameDestinationDuplicate()
    {
        MediaFile mediaFile = new(
            RelativePath: "DCIM/PHOTO_01.CR3",
            FullPath: "/mnt/backup1/DCIM/PHOTO_01.CR3",
            FileLength: 20 * 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw);

        DuplicateFileItem item = new(
            File: mediaFile,
            DestinationId: "backup1",
            DestinationName: "Backup Drive 1",
            IsPrimary: true,
            RelativePath: "DCIM/PHOTO_01.CR3",
            IsSameDestinationDuplicate: false);

        DuplicateFileItemViewModel vm = new(item);

        Assert.Equal("Backup copy", vm.RoleText);
    }

    [Fact]
    public void DuplicateFileItemViewModel_RendersPrimaryAndDuplicate_WhenSameDestinationDuplicate()
    {
        MediaFile mediaFile = new(
            RelativePath: "DCIM/PHOTO_01.CR3",
            FullPath: "/mnt/backup1/DCIM/PHOTO_01.CR3",
            FileLength: 20 * 1024 * 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw);

        DuplicateFileItem primaryItem = new(
            File: mediaFile,
            DestinationId: "backup1",
            DestinationName: "Backup Drive 1",
            IsPrimary: true,
            RelativePath: "DCIM/PHOTO_01.CR3",
            IsSameDestinationDuplicate: true);

        DuplicateFileItemViewModel primaryVm = new(primaryItem);
        Assert.Equal("Primary", primaryVm.RoleText);

        DuplicateFileItem duplicateItem = new(
            File: mediaFile,
            DestinationId: "backup1",
            DestinationName: "Backup Drive 1",
            IsPrimary: false,
            RelativePath: "DCIM/COPIES/PHOTO_01.CR3",
            IsSameDestinationDuplicate: true);

        DuplicateFileItemViewModel duplicateVm = new(duplicateItem);
        Assert.Equal("Duplicate", duplicateVm.RoleText);
    }

    [Fact]
    public void DestinationComparison_UsesFriendlyName_WhenMappingProvided()
    {
        MediaFile source = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw);

        Dictionary<string, FileMatchStatus> destStatuses = new()
        {
            ["dest_1"] = new("dest_1", "/backup", MediaStatus.Verified, "/backup/IMG_0001.CR3", null)
        };

        VerificationResultItem resultItem = new(source, destStatuses);
        Dictionary<string, string> destNames = new()
        {
            ["dest_1"] = "Samsung T7 Shield"
        };

        MediaItemViewModel vm = new(resultItem, destNames);

        Assert.Single(vm.DestinationComparisons);
        Assert.Equal("dest_1", vm.DestinationComparisons[0].DestinationId);
        Assert.Equal("Samsung T7 Shield", vm.DestinationComparisons[0].DestinationName);
    }

    [Fact]
    public void DestinationComparison_FallsBackToId_WhenMappingMissing()
    {
        MediaFile source = new(
            RelativePath: "DCIM/100CANON/IMG_0001.CR3",
            FullPath: "/card/DCIM/100CANON/IMG_0001.CR3",
            FileLength: 1024,
            LastWriteTimeUtc: DateTime.UtcNow,
            Category: MediaCategory.PhotoRaw);

        Dictionary<string, FileMatchStatus> destStatuses = new()
        {
            ["dest_2"] = new("dest_2", "/backup2", MediaStatus.Missing, null, null)
        };

        VerificationResultItem resultItem = new(source, destStatuses);
        MediaItemViewModel vm = new(resultItem);

        Assert.Single(vm.DestinationComparisons);
        Assert.Equal("dest_2", vm.DestinationComparisons[0].DestinationId);
        Assert.Equal("dest_2", vm.DestinationComparisons[0].DestinationName);
    }

    [Theory]
    [InlineData("DCIM/100CANON/IMG_0001.CR3", "DCIM/100CANON")]
    [InlineData("IMG_0001.CR3", "Top folder")]
    public void Folder_LeavesOutTheFileName(string relativePath, string expected)
    {
        MediaItemViewModel vm = CreateItem(relativePath, new());

        Assert.Equal(expected, vm.Folder);
    }

    [Theory]
    [InlineData(MediaStatus.Verified, StatusKind.Verified)]
    [InlineData(MediaStatus.Missing, StatusKind.Missing)]
    [InlineData(MediaStatus.Corrupt, StatusKind.Corrupt)]
    [InlineData(MediaStatus.Pending, StatusKind.NotChecked)]
    public void GetBackupStatus_IsTheResultOnThatBackup(MediaStatus status, StatusKind expected)
    {
        MediaItemViewModel vm = CreateItem("IMG_0001.CR3", new()
        {
            ["dest_1"] = new("dest_1", "/backup1", MediaStatus.Verified),
            ["dest_2"] = new("dest_2", "/backup2", status)
        });

        Assert.Equal(expected, vm.GetBackupStatus("dest_2"));
    }

    [Fact]
    public void GetBackupStatus_IsNotCheckedWithoutAResult()
    {
        MediaItemViewModel vm = CreateItem("IMG_0001.CR3", new()
        {
            ["dest_1"] = new("dest_1", "/backup1", MediaStatus.Verified)
        });

        Assert.Equal(StatusKind.NotChecked, vm.GetBackupStatus("dest_2"));
    }

    private static MediaItemViewModel CreateItem(string relativePath, Dictionary<string, FileMatchStatus> statuses)
    {
        MediaFile file = new(relativePath, "/card/" + relativePath, 1024, DateTime.UtcNow, MediaCategory.PhotoRaw);
        return new MediaItemViewModel(new VerificationResultItem(file, statuses));
    }
}
