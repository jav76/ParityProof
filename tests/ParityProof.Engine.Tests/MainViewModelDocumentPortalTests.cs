using System.IO;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.Engine.Tests;

/// <summary>
/// A check through the document portal could read a stale copy from memory and call it safe, so nothing may run there.
/// </summary>
public sealed class MainViewModelDocumentPortalTests
{
    private const string PORTAL_FOLDER = "/run/user/1000/doc/a1b2c3d4/DCIM";
    private const string PROBLEM = "Flatpak blocks direct access to ";

    [LinuxTheory]
    [InlineData(PORTAL_FOLDER, "")]
    [InlineData("", PORTAL_FOLDER)]
    [InlineData(PORTAL_FOLDER, null)]
    [InlineData("/media/user/card", PORTAL_FOLDER)]
    public void Validation_RefusesAPortalFolderEvenWhenTheOtherPathIsBlank(string? source, string? destination)
    {
        Assert.False(MainViewModel.TryValidateSourceAndDestinationPaths(source, destination, out string problem));
        Assert.StartsWith(PROBLEM + "'DCIM'", problem);
    }

    [LinuxTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Backup_IsNotAdded(bool throughLink)
    {
        using VerdictTestHarness harness = new();
        MainViewModel vm = harness.ViewModel;

        vm.AddDestination(throughLink ? CreateLink(harness, "nas") : PORTAL_FOLDER);

        Assert.Empty(vm.Destinations);
        AssertRefused(vm);
    }

    [LinuxTheory]
    [InlineData("verify", false)]
    [InlineData("verify", true)]
    [InlineData("duplicates", false)]
    [InlineData("duplicates", true)]
    public void Card_IsNotChecked(string operation, bool throughLink)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.AddDestination(harness.BackupDir);
            vm.SourcePath = throughLink ? CreateLink(harness, "card") : PORTAL_FOLDER;

            await RunAsync(vm, operation);

            AssertRefused(vm);
            AssertNothingRan(harness);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
        });
    }

    [LinuxTheory]
    [InlineData("verify")]
    [InlineData("duplicates")]
    public void BackupThatBecameAPortalFolder_IsNotChecked(string operation)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            ReplaceWithPortalLink(harness.BackupDir);

            await RunAsync(vm, operation);

            Assert.Contains(PROBLEM + "'ssd'", vm.Notice?.Message);
            AssertNothingRan(harness);
        });
    }

    [LinuxFact]
    public void BackupThatBecameAPortalFolder_IsNotCopiedTo()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            ReplaceWithPortalLink(harness.BackupDir);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Contains(PROBLEM + "'ssd'", vm.Notice?.Message);
            Assert.False(harness.Copier.Entered.IsCompleted);
        });
    }

    private static Task RunAsync(MainViewModel vm, string operation) =>
        (operation == "verify" ? vm.VerifyCommand : vm.ScanDuplicatesCommand).ExecuteAsync(null);

    private static string CreateLink(VerdictTestHarness harness, string name)
    {
        string link = Path.Combine(harness.RootDir, name);
        Directory.CreateSymbolicLink(link, PORTAL_FOLDER);
        return link;
    }

    private static void ReplaceWithPortalLink(string folder)
    {
        Directory.Delete(folder, recursive: true);
        Directory.CreateSymbolicLink(folder, PORTAL_FOLDER);
    }

    private static void AssertRefused(MainViewModel vm) =>
        VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Warning, PROBLEM);

    private static void AssertNothingRan(VerdictTestHarness harness)
    {
        Assert.Equal(0, harness.Engine.RunCount);
        Assert.False(harness.DuplicateAudit.Entered.IsCompleted);
    }
}
