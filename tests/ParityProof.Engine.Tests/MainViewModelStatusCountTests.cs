using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelStatusCountTests
{
    [Fact]
    public void CompletedRun_CountsEveryFileInExactlyOneStatus()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithEveryStatusAsync(harness);

            Assert.Equal(10, vm.TotalFiles);
            Assert.Equal(4, vm.VerifiedCount);
            Assert.Equal(3, vm.PartialCount);
            Assert.Equal(2, vm.MissingCount);
            Assert.Equal(1, vm.CorruptCount);
        });
    }

    [Theory]
    [InlineData("All", 10)]
    [InlineData("Verified", 4)]
    [InlineData("Partial", 3)]
    [InlineData("Missing", 2)]
    [InlineData("Corrupt", 1)]
    public void StatusTab_ListsExactlyTheFilesItCounts(string tab, int expectedCount)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithEveryStatusAsync(harness);

            vm.SetActiveTabCommand.Execute(tab);

            Assert.Equal(expectedCount, vm.FilteredItems.Count);
            if (tab != "All")
            {
                Assert.All(vm.FilteredItems, item => Assert.Equal(tab, item.StatusText));
            }
        });
    }

    [Fact]
    public void CompletionMessage_NamesEveryProblem()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithEveryStatusAsync(harness);

            Assert.StartsWith(
                "Verification complete: 4 verified, 3 partially backed up, 2 missing, 1 corrupt in ",
                vm.StatusMessage);
        });
    }

    [Fact]
    public void CompletionMessage_OmitsProblemsThatDidNotOccur()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();

            Assert.StartsWith("Verification complete: 1 verified in ", harness.ViewModel.StatusMessage);
        });
    }

    [Fact]
    public void ChangingInputs_ClearsThePartialCount()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithEveryStatusAsync(harness);

            vm.SourcePath = harness.CreateDirectory("OTHER_CARD");

            Assert.Equal(0, vm.PartialCount);
        });
    }

    private static async Task<MainViewModel> VerifyCardWithEveryStatusAsync(VerdictTestHarness harness)
    {
        MainViewModel vm = harness.ViewModel;
        string secondBackup = harness.CreateDirectory("nas");

        foreach (int number in Enumerable.Range(1, 10))
        {
            string photo = $"IMG_{number:0000}.JPG";
            harness.WritePhoto(harness.CardDir, photo);
            if (number <= 8)
            {
                harness.WritePhoto(harness.BackupDir, photo);
            }

            if (number <= 5)
            {
                harness.WritePhoto(secondBackup, photo);
            }
        }

        string corruptCopy = Path.Combine(secondBackup, "IMG_0005.JPG");
        byte[] content = File.ReadAllBytes(corruptCopy);
        content[0] ^= 0xFF;
        File.WriteAllBytes(corruptCopy, content);

        vm.SourcePath = harness.CardDir;
        vm.AddDestination(harness.BackupDir);
        vm.AddDestination(secondBackup);
        await vm.VerifyCommand.ExecuteAsync(null);
        return vm;
    }
}
