using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// What a check shows before it ends. None of it may look like a result.
/// </summary>
public sealed class MainViewModelLiveResultsTests : IDisposable
{
    private const MediaStatus OK = MediaStatus.Verified;
    private const MediaStatus GONE = MediaStatus.Missing;
    private const MediaStatus BAD = MediaStatus.Corrupt;
    private const string SO_FAR = "Problems found so far. The check is not finished. All files are listed at the end.";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_Live_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Problems_AreListedWhileTheCheckRunsButNothingLooksLikeAResult()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(OK, OK, GONE, BAD, OK);
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);
            await WaitUntilAsync(() => Lane(vm).Cells is not null);
            Assert.Equal([0, 0, 0, 0, 0], Lane(vm).Cells!.Select(cell => cell.FileCount - cell.NotCheckedCount));
            AssertNoResult();
            Assert.Empty(vm.AllItems);
            Assert.False(vm.IsFileListLive);
            Assert.Equal(
                "Problems are listed here as soon as they are found. All files are listed after the check.",
                vm.EmptyFileListText);

            // Every file that was checked is fine, but the others are not checked.
            run.Report(0, 1);
            await WaitUntilAsync(() => Statuses(vm).Contains(OK));
            Assert.Equal([OK, OK, MediaStatus.Pending, MediaStatus.Pending, MediaStatus.Pending], Statuses(vm));
            AssertNoResult();
            Assert.Empty(vm.AllItems);

            run.Report(2);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 1);
            Assert.Equal([OK, OK, GONE, MediaStatus.Pending, MediaStatus.Pending], Statuses(vm));
            AssertNoResult();

            // Even with a result for every file, only the end of the check decides.
            run.Report(4, 3);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 2);
            Assert.Equal([OK, OK, GONE, BAD, OK], Statuses(vm));
            Assert.Equal(["IMG_00003.JPG", "IMG_00004.JPG"], ListedFiles(vm));
            Assert.Equal([StatusKind.Missing, StatusKind.Corrupt], vm.FilteredItems.Select(item => item.StatusKind));
            Assert.Equal(["ssd"], vm.CheckedBackups.Select(backup => backup.Name));
            Assert.True(vm.IsFileListLive);
            Assert.Equal(SO_FAR, vm.LiveFileListText);
            Assert.False(vm.IsFileListEmpty);
            Assert.True(vm.AreFileToolsShown);
            AssertNoResult();

            run.Finish();
            await check.WaitAsync(_timeout);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            Assert.Null(vm.StripProgress);
            Assert.NotNull(vm.CardMap);
            Assert.False(vm.IsFileListLive);
            Assert.True(vm.AreCountsShown);
            Assert.True(vm.CanExportReport);
            Assert.Equal("Copy 2 files", vm.CopyButtonText);
            Assert.Equal(
                ["IMG_00004.JPG", "IMG_00003.JPG", "IMG_00001.JPG", "IMG_00002.JPG", "IMG_00005.JPG"],
                ListedFiles(vm));

            void AssertNoResult()
            {
                Assert.True(vm.IsOperationActive);
                Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
                Assert.Null(vm.LastVerificationSummary);
                Assert.Null(vm.CardMap);
                Assert.Null(vm.CheckFacts);
                Assert.False(vm.HasResults);
                Assert.False(vm.AreCountsShown);
                Assert.False(vm.IsCopyNext);
                Assert.False(vm.HasUnprotectedFiles);
                Assert.False(vm.CopyMissingCommand.CanExecute(null));
                Assert.False(vm.ExportReportCommand.CanExecute("html"));
            }
        });
    }

    [Fact]
    public void WithoutABackupThatIsTurnedOn_ProblemsAreStillListed()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(GONE, GONE, GONE);
            using MainViewModel vm = CreateViewModel(engine);
            vm.Setup.Destinations[0].IsEnabled = false;
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);

            run.Report(0);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 1);
            await WaitUntilAsync(() => vm.Run.Announcement == "First problem found. The check is not finished.");
            run.Report(1);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 2);
            Assert.Equal(["IMG_00001.JPG", "IMG_00002.JPG"], ListedFiles(vm));
            Assert.Equal(SO_FAR, vm.LiveFileListText);
            Assert.True(vm.IsFileListLive);
            Assert.False(vm.IsStripShown);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);

            run.Finish();
            await check.WaitAsync(_timeout);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            Assert.Equal(3, vm.FilteredItems.Count);
        });
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("failure")]
    public void AnUnfinishedCheck_LeavesNothingAndItsLateResultsStayOutOfTheNextOne(string end)
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(GONE, GONE, OK, OK);
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun first = await engine.WaitForRunAsync(1);
            first.Report(0);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 1);
            vm.SelectedMediaItem = vm.FilteredItems[0];

            // Not shown yet when the check ends.
            first.Report(1);
            if (end == "cancel")
            {
                vm.ConfirmCancelCommand.Execute(null);
            }
            else
            {
                first.Fail();
            }

            await check.WaitAsync(_timeout);
            AssertNothingIsShown(vm);
            Assert.Null(vm.SelectedMediaItem);
            first.Report(1);
            await Task.Delay(50);
            AssertNothingIsShown(vm);

            Task next = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun second = await engine.WaitForRunAsync(2);
            await WaitUntilAsync(() => Lane(vm).Cells is not null);
            first.Report(0, 1);
            second.Report(3);
            await WaitUntilAsync(() => Statuses(vm).Contains(OK));
            Assert.Equal([MediaStatus.Pending, MediaStatus.Pending, MediaStatus.Pending, OK], Statuses(vm));
            Assert.Empty(vm.AllItems);

            second.Finish();
            await next.WaitAsync(_timeout);
            Assert.Equal(4, vm.FilteredItems.Count);
        });
    }

    [Fact]
    public void InputsThatChangeDuringTheCheck_RemoveLiveResultsForGood()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(GONE, GONE, OK);
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);
            run.Report(0);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 1);

            vm.Setup.SelectedMode = VerificationMode.Full;
            AssertNothingIsShown(vm);
            Assert.Equal("Your files are listed here after the next check.", vm.EmptyFileListText);

            run.Report(1, 2);
            await WaitUntilAsync(() => vm.Run.Display.Headline == "Checking 3 of 3 files");
            AssertNothingIsShown(vm);

            run.Finish();
            await check.WaitAsync(_timeout);
            AssertNothingIsShown(vm);
            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void ACheckAfterACopy_StartsEmpty()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(GONE, OK);
            using MainViewModel vm = CreateViewModel(engine);
            WriteCardFile("DCIM/IMG_00001.JPG");
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            (await engine.WaitForRunAsync(1)).Finish();
            await check.WaitAsync(_timeout);
            Assert.Equal(2, vm.FilteredItems.Count);

            Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
            HeldRun second = await engine.WaitForRunAsync(2);
            await WaitUntilAsync(() => vm.StripProgress is [{ Cells: not null }]);

            Assert.Equal([MediaStatus.Pending, MediaStatus.Pending], Statuses(vm));
            Assert.Empty(vm.AllItems);
            Assert.Empty(vm.FilteredItems);
            Assert.False(vm.IsFileListOutdated);
            Assert.Equal(
                "Problems are listed here as soon as they are found. All files are listed after the check.",
                vm.EmptyFileListText);

            second.Report(0);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 1);
            Assert.True(vm.IsFileListLive);

            second.Finish();
            await copy.WaitAsync(_timeout);
            Assert.Equal(2, vm.FilteredItems.Count);
        });
    }

    [Fact]
    public void MoreProblemsOfAStatusThanTheLimit_AreListedAtTheEnd()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(Enumerable.Repeat(GONE, 700).ToArray());
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);

            run.Report(Enumerable.Range(0, 500).ToArray());
            await WaitUntilAsync(() => vm.FilteredItems.Count == 500);
            Assert.Equal(SO_FAR, vm.LiveFileListText);
            string shownText = SO_FAR;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.LiveFileListText))
                {
                    shownText = vm.LiveFileListText;
                }
            };

            run.Report(Enumerable.Range(500, 199).ToArray());
            await WaitUntilAsync(() => Lane(vm).Cells!.Sum(cell => cell.MissingCount) == 699);
            await WaitUntilAsync(() => shownText != SO_FAR);
            Assert.Equal(500, vm.AllItems.Count);
            Assert.Equal(500, vm.FilteredItems.Count);
            Assert.Equal(
                "Problems found so far, at most 500 of each status. The check is not finished. All files are listed at the end.",
                shownText);

            run.Finish();
            await check.WaitAsync(_timeout);
            Assert.Equal(700, vm.FilteredItems.Count);
        });
    }

    [Fact]
    public void ACorruptFileAfterManyMissingOnes_IsListedAtOnce()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(Enumerable.Repeat(GONE, 600).Append(BAD).ToArray());
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);
            vm.ActiveTab = "Corrupt";
            run.Report(Enumerable.Range(0, 600).ToArray());
            await WaitUntilAsync(() => vm.AllItems.Count > 0);
            Assert.True(vm.AreAllFilesHiddenByFilter);
            Assert.Equal(
                "Status: Corrupt. Until the check ends, only problems are listed, at most 500 of each status.",
                vm.HiddenFilesDetail);

            // Before the missing files that are still waiting for their row.
            run.Report(600);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 1);
            Assert.InRange(vm.AllItems.Count, 1, 400);
            Assert.Equal(["IMG_00601.JPG"], ListedFiles(vm));
            Assert.False(vm.AreAllFilesHiddenByFilter);

            await WaitUntilAsync(() => vm.AllItems.Count == 501);
            Assert.Equal(["IMG_00601.JPG"], ListedFiles(vm));

            run.Finish();
            await check.WaitAsync(_timeout);
        });
    }

    // In a sorted list, hundreds of new rows at once would stop the window for about a second.
    [Fact]
    public void ManyNewProblems_AreListedAFewAtATimeAndAlsoWithoutAnotherReport()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(Enumerable.Repeat(GONE, 200).ToArray());
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);
            SynchronizationContext uiThread = SynchronizationContext.Current!;
            List<int> rowsAtOnce = [];
            int newRows = 0;
            vm.FilteredItems.CollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Add && newRows++ == 0)
                {
                    uiThread.Post(_ =>
                    {
                        rowsAtOnce.Add(newRows);
                        newRows = 0;
                    }, null);
                }
            };

            run.Report(Enumerable.Range(0, 200).ToArray());
            await WaitUntilAsync(() => rowsAtOnce.Sum() == 200);

            Assert.All(rowsAtOnce, count => Assert.InRange(count, 1, 25));
            Assert.Equal(200, vm.AllItems.Count);
            Assert.Equal("IMG_00001.JPG", vm.FilteredItems[0].FileName);
            Assert.Equal("IMG_00200.JPG", vm.FilteredItems[199].FileName);

            run.Finish();
            await check.WaitAsync(_timeout);
        });
    }

    [Fact]
    public void NewProblems_KeepTheListAndTheSelectedFile()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(OK, GONE, BAD, GONE);
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);
            run.Report(1);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 1);
            MediaItemViewModel selected = vm.FilteredItems[0];
            vm.SelectedMediaItem = selected;
            vm.IsInspectorOpen = false;
            List<NotifyCollectionChangedAction> changes = [];
            vm.FilteredItems.CollectionChanged += (_, e) => changes.Add(e.Action);

            run.Report(2, 3);
            await WaitUntilAsync(() => vm.FilteredItems.Count == 3);

            Assert.Equal([NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add], changes);
            Assert.Same(selected, vm.SelectedMediaItem);

            run.Finish();
            await check.WaitAsync(_timeout);
            Assert.Equal("IMG_00002.JPG", vm.SelectedMediaItem?.FileName);
            Assert.Contains(vm.SelectedMediaItem, vm.FilteredItems);
            Assert.False(vm.IsInspectorOpen);
        });
    }

    [Fact]
    public void AFilterDuringTheCheck_AppliesToNewProblemsAndIsClearedAtTheEnd()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(OK, GONE, BAD, GONE);
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);
            vm.ActiveTab = "Corrupt";

            run.Report(1);
            await WaitUntilAsync(() => vm.AllItems.Count == 1);
            Assert.Empty(vm.FilteredItems);
            Assert.True(vm.AreAllFilesHiddenByFilter);
            Assert.True(vm.IsFileListLive);

            run.Report(2, 3);
            await WaitUntilAsync(() => vm.AllItems.Count == 3);
            Assert.Equal(["IMG_00003.JPG"], ListedFiles(vm));
            Assert.False(vm.AreAllFilesHiddenByFilter);

            run.Finish();
            await check.WaitAsync(_timeout);
            Assert.Equal("All", vm.ActiveTab);
            Assert.Equal(4, vm.FilteredItems.Count);
        });
    }

    [Fact]
    public void AnotherWidthDuringTheCheck_DividesTheLiveCells()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldVerificationEngine engine = new(OK, GONE, OK, OK);
            using MainViewModel vm = CreateViewModel(engine);
            Task check = vm.VerifyCommand.ExecuteAsync(null);
            HeldRun run = await engine.WaitForRunAsync(1);
            run.Report(0, 1, 2);
            await WaitUntilAsync(() => Statuses(vm).Contains(GONE));
            Assert.Equal([OK, GONE, OK, MediaStatus.Pending], Statuses(vm));

            vm.FitCardMap(2);
            await WaitUntilAsync(() => Lane(vm).Cells!.Count == 2);
            Assert.Equal([GONE, MediaStatus.Pending], Statuses(vm));

            run.Finish();
            await check.WaitAsync(_timeout);
            Assert.Equal(2, vm.CardMap!.CellCount);
        });
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }

    private MainViewModel CreateViewModel(HeldVerificationEngine engine)
    {
        MainViewModel vm = TestViewModel.Create(engine);
        vm.Setup.SourcePath = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        vm.Setup.AddDestination(Directory.CreateDirectory(Path.Combine(_rootDir, "ssd")).FullName);
        return vm;
    }

    private void WriteCardFile(string relativePath)
    {
        string path = Path.Combine(_rootDir, "card", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1]);
    }

    private static void AssertNothingIsShown(MainViewModel vm)
    {
        Assert.Null(Lane(vm).Cells);
        Assert.Null(vm.CardMap);
        Assert.Empty(vm.AllItems);
        Assert.Empty(vm.FilteredItems);
        Assert.Empty(vm.CheckedBackups);
        Assert.False(vm.IsFileListLive);
        Assert.True(vm.IsFileListEmpty);
        Assert.NotEqual(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
        Assert.Null(vm.LastVerificationSummary);
    }

    private static ParityStripProgress Lane(MainViewModel vm) => Assert.Single(vm.StripProgress!);

    private static IEnumerable<MediaStatus> Statuses(MainViewModel vm) => Lane(vm).Cells!.Select(cell => cell.Status);

    private static IEnumerable<string> ListedFiles(MainViewModel vm) => vm.FilteredItems.Select(item => item.FileName);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < _timeout, "The expected state was not reached in time.");
            await Task.Delay(5);
        }
    }
}
