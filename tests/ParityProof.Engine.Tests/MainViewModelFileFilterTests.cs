using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelFileFilterTests
{
    [Fact]
    public void UnsafeResult_ListsProblemsFirst()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);

            Assert.Equal(["IMG_0003.JPG", "MVI_0004.MP4", "IMG_0001.JPG", "IMG_0002.JPG", "IMG_0005.JPG"], ListedFiles(vm));
        });
    }

    [Fact]
    public void SelectedRange_CoversTheSameFilesInTheMapAndInTheList()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);

            vm.SelectedRange = new ParityMapRange(3, 2);

            Assert.Equal(["MVI_0004.MP4", "IMG_0005.JPG"], ListedFiles(vm));
            Assert.Equal(
                ["MVI_0004.MP4", "IMG_0005.JPG"],
                vm.CardMap!.Files.Skip(3).Take(2).Select(file => file.SourceFile.RelativePath));
            Assert.Equal(["ssd"], vm.CardMap.Rows.Select(row => row.Destination.Name));
            Assert.True(vm.IsRangeShown);
            Assert.Equal("Showing only frames 0004 to 0005", vm.RangeText);
        });
    }

    [Fact]
    public void RangeTabAndSearch_Combine_AndTabCountsStayForTheWholeCard()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);

            vm.SelectedRange = new ParityMapRange(0, 3);
            vm.SetActiveTabCommand.Execute("Verified");
            Assert.Equal(["IMG_0001.JPG", "IMG_0002.JPG"], ListedFiles(vm));

            vm.SearchText = " 0002 ";
            vm.ApplyFilterCommand.Execute(null);
            Assert.Equal(["IMG_0002.JPG"], ListedFiles(vm));

            vm.ClearRangeCommand.Execute(null);
            vm.SearchText = "000";
            vm.ApplyFilterCommand.Execute(null);
            Assert.Equal(["IMG_0001.JPG", "IMG_0002.JPG", "IMG_0005.JPG"], ListedFiles(vm));
            Assert.False(vm.IsRangeShown);

            Assert.Equal(5, vm.TotalFiles);
            Assert.Equal(3, vm.VerifiedCount);
            Assert.Equal(2, vm.MissingCount);
        });
    }

    [Fact]
    public void NothingMatches_SaysWhyAndCanBeCleared()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);
            Assert.False(vm.AreAllFilesHiddenByFilter);

            vm.SetActiveTabCommand.Execute("Missing");
            vm.SelectedRange = new ParityMapRange(0, 2);
            Assert.True(vm.AreAllFilesHiddenByFilter);
            Assert.Equal("Status: Missing. Range: frames 0001 to 0002.", vm.HiddenFilesDetail);

            vm.SearchText = "wedding";
            vm.ApplyFilterCommand.Execute(null);
            Assert.Equal("Status: Missing. Range: frames 0001 to 0002. Search: \"wedding\".", vm.HiddenFilesDetail);

            vm.ClearFileFiltersCommand.Execute(null);

            Assert.False(vm.AreAllFilesHiddenByFilter);
            Assert.Equal(5, vm.FilteredItems.Count);
            AssertNoFilter(vm);
        });
    }

    [Theory]
    [InlineData("card")]
    [InlineData("card removed")]
    [InlineData("backup added")]
    [InlineData("backup disabled")]
    [InlineData("mode")]
    [InlineData("media filter")]
    [InlineData("new verification")]
    public void ChangedInputs_RemoveEveryFilter(string change)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);
            vm.SelectedRange = new ParityMapRange(1, 3);
            vm.SetActiveTabCommand.Execute("Verified");
            vm.SearchText = "IMG";
            vm.DuplicateFilterMode = "RedundancyOnly";
            vm.ApplyFilterCommand.Execute(null);
            vm.SelectedMediaItem = vm.FilteredItems[0];

            switch (change)
            {
                case "card":
                    vm.Setup.SourcePath = harness.CreateDirectory("OTHER_CARD");
                    break;
                case "card removed":
                    harness.ChangeDrive(harness.CardDir, DriveEventType.Removed);
                    break;
                case "backup added":
                    vm.Setup.AddDestination(harness.CreateDirectory("nas"));
                    break;
                case "backup disabled":
                    vm.Setup.Destinations[0].IsEnabled = false;
                    break;
                case "mode":
                    vm.Setup.SelectedMode = VerificationMode.Deep;
                    break;
                case "media filter":
                    vm.Setup.SelectedPreset = FilterPreset.PhotosOnly;
                    break;
                case "new verification":
                    harness.Engine.Gate.FailureToThrow = new InvalidOperationException("Card reader failed");
                    await vm.VerifyCommand.ExecuteAsync(null);
                    break;
            }

            AssertNoFilter(vm);
            Assert.Equal("All", vm.DuplicateFilterMode);
            Assert.Null(vm.CardMap);
            Assert.Null(vm.HighlightedFile);
            Assert.False(vm.AreAllFilesHiddenByFilter);
        });
    }

    [Fact]
    public void ChangedBackups_KeepTheDuplicatesViewOpen_ButANewVerificationShowsTheFiles()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);
            vm.SetActiveTabCommand.Execute("Duplicates");

            vm.Setup.AddDestination(harness.CreateDirectory("nas"));
            Assert.Equal("Duplicates", vm.ActiveTab);

            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal("All", vm.ActiveTab);
            Assert.False(vm.IsDuplicatesTabActive);
        });
    }

    [Fact]
    public void SelectingARangeInTheDuplicatesView_ShowsTheFiles()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);
            vm.SetActiveTabCommand.Execute("Duplicates");

            vm.SelectedRange = new ParityMapRange(2, 1);

            Assert.False(vm.IsDuplicatesTabActive);
            Assert.Equal(["IMG_0003.JPG"], ListedFiles(vm));
            Assert.Equal("Showing only IMG_0003.JPG", vm.RangeText);

            vm.SetActiveTabCommand.Execute("Duplicates");
            Assert.False(vm.IsRangeShown);
        });
    }

    [Fact]
    public void SelectedFile_IsHighlightedInTheMap()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithGapAsync(harness);
            List<string?> changes = [];
            vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

            vm.SelectedMediaItem = vm.FilteredItems[1];

            Assert.Same(vm.CardMap!.Files[3], vm.HighlightedFile);
            Assert.Contains(nameof(MainViewModel.HighlightedFile), changes);
        });
    }

    private static void AssertNoFilter(MainViewModel vm)
    {
        Assert.Null(vm.SelectedRange);
        Assert.Equal("All", vm.ActiveTab);
        Assert.Equal(string.Empty, vm.SearchText);
        Assert.False(vm.IsRangeShown);
        Assert.Equal(string.Empty, vm.RangeText);
        Assert.Equal(string.Empty, vm.HiddenFilesDetail);
    }

    private static IEnumerable<string> ListedFiles(MainViewModel vm) => vm.FilteredItems.Select(item => item.FileName);

    /// <summary>
    /// Five files in the order they were shot. The third and the fourth are not on the backup.
    /// </summary>
    private static async Task<MainViewModel> VerifyCardWithGapAsync(VerdictTestHarness harness)
    {
        harness.WriteBackedUpPhoto("IMG_0001.JPG");
        harness.WriteBackedUpPhoto("IMG_0002.JPG");
        harness.WritePhoto(harness.CardDir, "IMG_0003.JPG");
        harness.WritePhoto(harness.CardDir, "MVI_0004.MP4");
        harness.WriteBackedUpPhoto("IMG_0005.JPG");

        MainViewModel vm = harness.ViewModel;
        vm.Setup.SelectedPreset = FilterPreset.PhotosAndVideos;
        vm.Setup.SourcePath = harness.CardDir;
        vm.Setup.AddDestination(harness.BackupDir);
        await vm.VerifyCommand.ExecuteAsync(null);
        return vm;
    }
}
