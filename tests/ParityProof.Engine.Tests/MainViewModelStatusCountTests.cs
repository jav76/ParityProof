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
    public void Verdict_NamesEveryProblem()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithEveryStatusAsync(harness);

            Assert.Equal(
                "2 files are missing from every backup. 1 file has a corrupt or unreadable copy. " +
                "Another 3 files are on only some of the backups. Checked 2 backups: ssd and nas.",
                vm.Verdict.Explanation);
        });
    }

    [Fact]
    public void Verdict_OmitsProblemsThatDidNotOccur()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();

            Assert.Equal(
                "The only file has a good copy on every backup. Checked 1 backup: ssd.",
                harness.ViewModel.Verdict.Explanation);
        });
    }

    [Fact]
    public void ChangingInputs_ClearsThePartialCount()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = await VerifyCardWithEveryStatusAsync(harness);

            vm.Setup.SourcePath = harness.CreateDirectory("OTHER_CARD");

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

        vm.Setup.SourcePath = harness.CardDir;
        vm.Setup.AddDestination(harness.BackupDir);
        vm.Setup.AddDestination(secondBackup);
        await vm.VerifyCommand.ExecuteAsync(null);
        return vm;
    }
}
