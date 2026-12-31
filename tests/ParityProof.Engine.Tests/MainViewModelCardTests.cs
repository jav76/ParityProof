using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Looks at the folder of the card that take a while, as on a server that is switched off.
/// </summary>
public sealed class MainViewModelCardTests
{
    private const string NOT_FOUND = "This folder was not found.";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALateAnswerAboutTheCardBefore_SaysNothingAboutTheNewOne(bool isNewCardFound)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            using ScriptedCardFolders folders = new(harness.ViewModel);
            string earlier = Path.Combine(harness.RootDir, "earlier");
            string current = Path.Combine(harness.RootDir, "current");
            harness.ViewModel.SourcePath = earlier;
            Task earlierLook = harness.ViewModel.LatestCardLook;
            harness.ViewModel.SourcePath = current;

            folders.Answer(current, isNewCardFound);
            await WaitForAsync(harness.ViewModel.LatestCardLook);
            folders.Answer(earlier, !isNewCardFound);
            await WaitForAsync(earlierLook);

            Assert.Equal(
                new SetupStep(1, "Choose the card", isNewCardFound ? current : NOT_FOUND, IsDone: isNewCardFound),
                harness.ViewModel.SetupSteps[0]);
        });
    }

    [Fact]
    public void ALookWithoutAnAnswer_IsNotRepeatedEachTimeTheWindowIsActivated()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            using ScriptedCardFolders folders = new(harness.ViewModel);
            MainViewModel vm = harness.ViewModel;
            vm.SourcePath = harness.CardDir;
            Task look = vm.LatestCardLook;

            vm.RefreshBackups();
            vm.RefreshBackups();
            Assert.Same(look, vm.LatestCardLook);

            // A drive that was just plugged in can be the card.
            harness.ChangeDrive(harness.CreateDirectory("other"), DriveEventType.Inserted);
            Assert.NotSame(look, vm.LatestCardLook);

            folders.Answer(harness.CardDir, isFound: true);
            await WaitForAsync(vm.LatestCardLook);
            Assert.True(vm.SetupSteps[0].IsDone);

            look = vm.LatestCardLook;
            vm.RefreshBackups();
            Assert.NotSame(look, vm.LatestCardLook);
            await WaitForAsync(vm.LatestCardLook);
        });
    }

    [Fact]
    public void ACardThatIsFoundMissingDuringTheCheck_DiscardsTheResults()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WriteBackedUpPhoto("IMG_0001.JPG");
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            harness.Engine.FinishGate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);
            await harness.Engine.Finishing.WaitAsync(_timeout);

            Directory.Delete(harness.CardDir, recursive: true);
            harness.ChangeDrive(harness.CreateDirectory("other"), DriveEventType.Removed);
            await WaitForAsync(vm.LatestCardLook);
            harness.Engine.FinishGate.Open();
            await run.WaitAsync(_timeout);

            harness.AssertVerdictCleared();
            Assert.Equal("The card was disconnected, so the last result no longer applies.", vm.Verdict.Explanation);
        });
    }

    [Fact]
    public void BackupsWithTheSameFolderName_AreToldApartInTheSetupSteps()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            harness.ViewModel.AddDestination(harness.CreateDirectory("T7/Photos"));
            harness.ViewModel.AddDestination(harness.CreateDirectory("NAS/Photos"));
            await BackupReadings.WaitAsync(harness.ViewModel);

            Assert.Equal("T7/Photos, NAS/Photos", harness.ViewModel.SetupSteps[1].Text);
        });
    }

    // A look that follows from a drive event answers on the dispatcher, so its queue has to be emptied too.
    private static async Task WaitForAsync(Task look)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!look.IsCompleted)
        {
            Assert.True(watch.Elapsed < _timeout, "The folder of the card was not looked at in time.");
            await Task.Delay(5);
            Dispatcher.CurrentDispatcher.RunJobs();
        }
    }

    /// <summary>
    /// Folders that do not answer until the test says if they are there.
    /// </summary>
    private sealed class ScriptedCardFolders : IDisposable
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _answers = new();

        public ScriptedCardFolders(MainViewModel viewModel)
        {
            viewModel.DoesCardFolderExist = path => GetAnswer(path).Task.GetAwaiter().GetResult();
        }

        public void Answer(string path, bool isFound) => GetAnswer(path).TrySetResult(isFound);

        public void Dispose()
        {
            foreach (TaskCompletionSource<bool> answer in _answers.Values)
            {
                answer.TrySetResult(false);
            }
        }

        private TaskCompletionSource<bool> GetAnswer(string path) => _answers.GetOrAdd(path, _ => new());
    }
}
