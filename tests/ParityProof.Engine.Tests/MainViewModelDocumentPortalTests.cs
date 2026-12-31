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
        Assert.False(FolderRules.CanUseTogether(source, destination, out string problem));
        Assert.StartsWith(PROBLEM + "'DCIM'", problem);
    }

    [LinuxTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Backup_IsNotAdded(bool throughLink)
    {
        using VerdictTestHarness harness = new();
        MainViewModel vm = harness.ViewModel;

        vm.Setup.AddDestination(throughLink ? CreateLink(harness, "nas") : PORTAL_FOLDER);

        Assert.Empty(vm.Setup.Destinations);
        Assert.StartsWith(PROBLEM, vm.Setup.BackupsProblem);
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
            vm.Setup.AddDestination(harness.BackupDir);
            vm.Setup.SourcePath = throughLink ? CreateLink(harness, "card") : PORTAL_FOLDER;

            await RunAsync(vm, operation);

            Assert.StartsWith(PROBLEM, vm.Setup.CardProblem);
            AssertNothingRan(harness);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
        });
    }

    [LinuxTheory]
    [InlineData("verify", "Check not done.")]
    [InlineData("duplicates", "Duplicate scan not done.")]
    public void BackupThatBecameAPortalFolder_IsNotChecked(string operation, string announcement)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            string photos = Directory.CreateDirectory(Path.Combine(harness.CardDir, "DCIM")).FullName;
            vm.Setup.SourcePath = photos;
            vm.Setup.AddDestination(harness.BackupDir);
            ReplaceWithPortalLink(harness.BackupDir);

            await RunAsync(vm, operation);

            Assert.Contains(PROBLEM + "'ssd'", vm.Setup.Destinations[0].Problem);
            AssertNothingRan(harness);
            Assert.Equal(announcement, vm.Run.Announcement);

            harness.ChangeDrive(harness.CardDir, DriveEventType.Removed);
            Assert.Equal(photos, vm.Setup.SourcePath);
            Assert.Contains(PROBLEM + "'ssd'", vm.Setup.Destinations[0].Problem);
        });
    }

    [LinuxFact]
    public void BackupThatBecameAPortalFolder_IsNotCopiedTo()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);
            await harness.VerifyCardWithNewPhotoAsync();
            ReplaceWithPortalLink(harness.BackupDir);

            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.Contains(PROBLEM + "'ssd'", vm.Setup.Destinations[0].Problem);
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

    private static void AssertNothingRan(VerdictTestHarness harness)
    {
        Assert.Equal(0, harness.Engine.RunCount);
        Assert.False(harness.DuplicateAudit.Entered.IsCompleted);
    }
}
