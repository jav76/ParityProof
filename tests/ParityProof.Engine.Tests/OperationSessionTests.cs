using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.App.Operations;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class OperationSessionTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    private readonly ManualTimeProvider _time = new();
    private readonly OperationSession _session;
    private readonly List<OperationSnapshot> _published = new();

    public OperationSessionTests()
    {
        _session = new OperationSession(_time);
        _session.Changed += _published.Add;
    }

    private OperationState State => _session.Current.State;

    [Fact]
    public void Run_AppliesTheResultWhileStillActiveAndThenCompletes()
    {
        UiThreadSimulator.Run(async () =>
        {
            int uiThread = Environment.CurrentManagedThreadId;
            int workThread = 0;
            int applyThread = 0;
            int applied = 0;
            OperationState stateWhileApplying = OperationState.Idle;
            HeldStep held = new();

            Task<OperationOutcome> run = _session.RunAsync(async context =>
            {
                workThread = Environment.CurrentManagedThreadId;
                applied = await context.StepAsync(OperationKind.Verification, held.RunAsync);
                applyThread = Environment.CurrentManagedThreadId;
                stateWhileApplying = State;
            });
            await held.Started.WaitAsync(_timeout);

            Assert.NotEqual(uiThread, held.ThreadId);
            held.Finish(42);
            Assert.Equal(OperationOutcome.Completed, await run.WaitAsync(_timeout));

            Assert.Equal(42, applied);
            Assert.Equal((uiThread, uiThread), (workThread, applyThread));
            Assert.Equal(OperationState.Running, stateWhileApplying);
            Assert.Equal(OperationKind.Verification, _session.Current.Kind);
            Assert.Null(_session.Current.Error);
            AssertStates(OperationState.Running, OperationState.Completed);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_StopsTheRunWithoutAResult(bool whilePaused)
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new() { ObservesCancellation = true };
            bool wasApplied = false;
            Task<OperationOutcome> run = _session.RunAsync(async context =>
            {
                await context.StepAsync(OperationKind.Verification, held.RunAsync);
                wasApplied = true;
            });
            OperationStep step = await held.Started.WaitAsync(_timeout);
            if (whilePaused)
            {
                await PauseAsync(step);
            }

            _session.Cancel();

            Assert.Equal(OperationState.Cancelling, State);
            Assert.True(step.CancellationToken.IsCancellationRequested);
            Assert.False(step.PauseToken.IsPaused);
            Assert.Equal(OperationOutcome.Cancelled, await run.WaitAsync(_timeout));
            Assert.Equal(OperationState.Cancelled, State);
            Assert.Null(_session.Current.Error);
            Assert.False(wasApplied);
        });
    }

    [Fact]
    public void Cancel_WinsOverWorkThatFinishesAnyway()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            bool wasApplied = false;
            Task<OperationOutcome> run = _session.RunAsync(async context =>
            {
                await context.StepAsync(OperationKind.Verification, held.RunAsync);
                wasApplied = true;
            });
            await held.Started.WaitAsync(_timeout);

            _session.Cancel();
            held.Finish(1);

            Assert.Equal(OperationOutcome.Cancelled, await run.WaitAsync(_timeout));
            Assert.False(wasApplied);
            AssertStates(OperationState.Running, OperationState.Cancelling, OperationState.Cancelled);
        });
    }

    [Fact]
    public void Cancel_ReachesTheEngineEvenIfAHandlerThrows()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);
            await PauseAsync(step);
            IOException handlerFailure = new();
            _session.Changed += snapshot =>
            {
                if (snapshot.State == OperationState.Cancelling)
                {
                    throw handlerFailure;
                }
            };

            Assert.Same(handlerFailure, Assert.Throws<IOException>(_session.Cancel));

            Assert.True(step.CancellationToken.IsCancellationRequested);
            Assert.False(step.PauseToken.IsPaused);
            held.Finish(1);
            Assert.Equal(OperationOutcome.Cancelled, await run.WaitAsync(_timeout));
        });
    }

    [Fact]
    public void Cancel_Twice_IsPublishedOnce()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            await held.Started.WaitAsync(_timeout);

            _session.Cancel();
            _session.Cancel();
            held.Finish(1);

            Assert.Equal(OperationOutcome.Cancelled, await run.WaitAsync(_timeout));
            AssertStates(OperationState.Running, OperationState.Cancelling, OperationState.Cancelled);
        });
    }

    [Fact]
    public void Cancel_BetweenSteps_StartsNoFurtherStep()
    {
        UiThreadSimulator.Run(async () =>
        {
            bool hasSecondStepStarted = false;

            OperationOutcome outcome = await _session.RunAsync(async context =>
            {
                await context.StepAsync(OperationKind.BackupCopy, _ => Task.FromResult(1));
                _session.Cancel();
                await context.StepAsync(OperationKind.Verification, _ =>
                {
                    hasSecondStepStarted = true;
                    return Task.FromResult(1);
                });
            }).WaitAsync(_timeout);

            Assert.Equal(OperationOutcome.Cancelled, outcome);
            Assert.False(hasSecondStepStarted);
            Assert.All(_published, snapshot => Assert.Equal(OperationKind.BackupCopy, snapshot.Kind));
        });
    }

    [Fact]
    public void Cancel_AfterTheLastStep_StillEndsAsCancelled()
    {
        UiThreadSimulator.Run(async () =>
        {
            OperationOutcome outcome = await _session.RunAsync(async context =>
            {
                await context.StepAsync(OperationKind.Verification, _ => Task.FromResult(1));
                _session.Cancel();
            }).WaitAsync(_timeout);

            Assert.Equal(OperationOutcome.Cancelled, outcome);
            Assert.Equal(OperationState.Cancelled, State);
        });
    }

    [Fact]
    public void Failure_IsReportedAndTheNextRunStartsClean()
    {
        UiThreadSimulator.Run(async () =>
        {
            IOException failure = new("Drive went offline");
            OperationOutcome outcome = await RunStepAsync(_ => throw failure).WaitAsync(_timeout);

            Assert.Equal(OperationOutcome.Failed, outcome);
            Assert.Equal(OperationState.Failed, State);
            Assert.Same(failure, _session.Current.Error);

            Assert.Equal(OperationOutcome.Completed, await RunStepAsync(_ => Task.FromResult(1)).WaitAsync(_timeout));
            Assert.Null(_session.Current.Error);
        });
    }

    [Fact]
    public void Failure_WhileCancelling_IsAFailure()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            await held.Started.WaitAsync(_timeout);
            IOException failure = new("Could not remove the partial file");

            _session.Cancel();
            held.Fail(failure);

            Assert.Equal(OperationOutcome.Failed, await run.WaitAsync(_timeout));
            Assert.Same(failure, _session.Current.Error);
            AssertStates(OperationState.Running, OperationState.Cancelling, OperationState.Failed);
        });
    }

    [Fact]
    public void CancellationNobodyAskedFor_IsAFailure()
    {
        UiThreadSimulator.Run(async () =>
        {
            OperationCanceledException timeout = new("The drive did not answer");

            Assert.Equal(OperationOutcome.Failed, await RunStepAsync(_ => throw timeout).WaitAsync(_timeout));
            Assert.Same(timeout, _session.Current.Error);
        });
    }

    [Fact]
    public void Failure_BeforeTheFirstStep_IsStillPublished()
    {
        UiThreadSimulator.Run(async () =>
        {
            await RunStepAsync(_ => Task.FromResult(1)).WaitAsync(_timeout);
            InvalidOperationException failure = new();

            Assert.Equal(OperationOutcome.Failed, await _session.RunAsync(_ => throw failure).WaitAsync(_timeout));

            Assert.Equal(OperationState.Failed, State);
            Assert.Null(_session.Current.Kind);
            Assert.Same(failure, _session.Current.Error);
        });
    }

    [Fact]
    public void PauseAndResume_FollowTheEngineAndThenTheUser()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);

            _session.TogglePause();
            Assert.Equal(OperationState.Pausing, State);
            Assert.True(step.PauseToken.IsPaused);

            _session.TogglePause();
            Assert.Equal(OperationState.Pausing, State);

            await ReportAsync(step, "paused", isPaused: true);
            Assert.Equal(OperationState.Paused, State);

            _session.TogglePause();
            Assert.Equal(OperationState.Running, State);
            Assert.False(step.PauseToken.IsPaused);

            held.Finish(1);
            Assert.Equal(OperationOutcome.Completed, await run.WaitAsync(_timeout));
        });
    }

    [Fact]
    public void Pause_RequestedWhileResuming_ReachesTheEngine()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);
            await PauseAsync(step);
            _session.Changed += snapshot =>
            {
                if (snapshot.State == OperationState.Running)
                {
                    _session.TogglePause();
                }
            };

            _session.TogglePause();

            Assert.Equal(OperationState.Pausing, State);
            Assert.True(step.PauseToken.IsPaused);
            held.Finish(1);
            await run.WaitAsync(_timeout);
        });
    }

    // Reports are queued to the UI thread, so one made before a request can arrive after it.
    [Fact]
    public void LateReports_UpdateProgressButNeverUndoARequest()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);

            await ReportAsync(step, "paused before any request", isPaused: true);
            Assert.Equal(OperationState.Running, State);

            _session.TogglePause();
            await ReportAsync(step, "running after the pause request", isPaused: false);
            Assert.Equal(OperationState.Pausing, State);

            await ReportAsync(step, "paused", isPaused: true);
            await ReportAsync(step, "running after the pause", isPaused: false);
            Assert.Equal(OperationState.Paused, State);

            _session.TogglePause();
            await ReportAsync(step, "paused after the resume", isPaused: true);
            Assert.Equal(OperationState.Running, State);

            _session.Cancel();
            await ReportAsync(step, "running after the cancel", isPaused: false);
            Assert.Equal(OperationState.Cancelling, State);
            await ReportAsync(step, "paused after the cancel", isPaused: true);
            Assert.Equal(OperationState.Cancelling, State);

            held.Finish(1);
            Assert.Equal(OperationOutcome.Cancelled, await run.WaitAsync(_timeout));
        });
    }

    [Theory]
    [InlineData(OperationState.Completed)]
    [InlineData(OperationState.Cancelled)]
    [InlineData(OperationState.Failed)]
    public void LateReports_AfterTheEnd_AreIgnored(OperationState endState)
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new() { ObservesCancellation = true };
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);
            switch (endState)
            {
                case OperationState.Completed:
                    held.Finish(1);
                    break;
                case OperationState.Cancelled:
                    _session.Cancel();
                    break;
                default:
                    held.Fail(new IOException());
                    break;
            }

            await run.WaitAsync(_timeout);
            OperationSnapshot finished = _session.Current;
            Assert.Equal(endState, finished.State);

            PostReport(step, "running", isPaused: false);
            PostReport(step, "paused", isPaused: true);
            await Task.Yield();

            Assert.Same(finished, _session.Current);
            Assert.Same(finished, _published[^1]);
        });
    }

    [Fact]
    public void LateReports_FromThePreviousStep_AreIgnored()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep copy = new();
            HeldStep verification = new();
            Task<OperationOutcome> run = RunTwoStepsAsync(copy, verification);
            OperationStep copyStep = await copy.Started.WaitAsync(_timeout);
            copy.Finish(1);
            await verification.Started.WaitAsync(_timeout);

            PostReport(copyStep, "copying", isPaused: false);
            await Task.Yield();

            Assert.Equal(string.Empty, _session.Current.Progress.CurrentFile);
            verification.Finish(1);
            await run.WaitAsync(_timeout);
        });
    }

    // Ending the work on the UI thread makes the step continue at once, with its last report still in the queue.
    [Fact]
    public void LastReportBeforeTheEnd_IsApplied()
    {
        UiThreadSimulator.Run(async () =>
        {
            TaskCompletionSource<OperationStep> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<int> end = new();
            Task<OperationOutcome> run = RunStepAsync(step =>
            {
                started.SetResult(step);
                return end.Task;
            });
            OperationStep step = await started.Task.WaitAsync(_timeout);

            PostReport(step, "last report", isPaused: false);
            end.SetResult(1);

            Assert.Equal(OperationOutcome.Completed, await run.WaitAsync(_timeout));
            Assert.Equal("last report", _session.Current.Progress.CurrentFile);
        });
    }

    [Theory]
    [InlineData(OperationState.Completed)]
    [InlineData(OperationState.Cancelled)]
    [InlineData(OperationState.Failed)]
    public void TheEnd_LeavesNoLiveResults(OperationState endState)
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new() { ObservesCancellation = true };
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);
            LiveResults results = new([], cellCount: 1);
            step.Report<int>(_ => new OperationProgress { LiveResults = results }).Report(0);
            await Task.Yield();
            Assert.Same(results, _session.Current.Progress.LiveResults);

            switch (endState)
            {
                case OperationState.Completed:
                    held.Finish(1);
                    break;
                case OperationState.Cancelled:
                    _session.Cancel();
                    break;
                default:
                    held.Fail(new IOException());
                    break;
            }

            await run.WaitAsync(_timeout);
            Assert.Equal(endState, State);
            Assert.Null(_session.Current.Progress.LiveResults);
        });
    }

    [Fact]
    public void SecondRun_IsRefusedAndChangesNothing()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            List<(OperationOutcome Outcome, bool ChangedAnything)> refusals = new();
            bool wasRefusedWorkCalled = false;

            async Task TryStartAnotherAsync()
            {
                OperationSnapshot before = _session.Current;
                OperationOutcome outcome = await _session.RunAsync(_ =>
                {
                    wasRefusedWorkCalled = true;
                    return Task.CompletedTask;
                });
                refusals.Add((outcome, !ReferenceEquals(before, _session.Current)));
            }

            Task<OperationOutcome> run = _session.RunAsync(async context =>
            {
                await TryStartAnotherAsync();
                await context.StepAsync(OperationKind.BackupCopy, held.RunAsync);
                await TryStartAnotherAsync();
                await context.StepAsync(OperationKind.Verification, _ => Task.FromResult(1));
                await TryStartAnotherAsync();
            });
            await held.Started.WaitAsync(_timeout);
            await TryStartAnotherAsync();
            held.Finish(1);

            Assert.Equal(OperationOutcome.Completed, await run.WaitAsync(_timeout));
            Assert.Equal(4, refusals.Count);
            Assert.All(refusals, refusal => Assert.Equal((OperationOutcome.NotStarted, false), refusal));
            Assert.False(wasRefusedWorkCalled);
        });
    }

    [Fact]
    public void NextRun_CanStartFromTheFinalEvent()
    {
        UiThreadSimulator.Run(async () =>
        {
            Task<OperationOutcome>? next = null;
            _session.Changed += snapshot =>
            {
                if (snapshot.State == OperationState.Completed && next is null)
                {
                    next = RunStepAsync(_ => Task.FromResult(2));
                }
            };

            await RunStepAsync(_ => Task.FromResult(1)).WaitAsync(_timeout);

            Assert.NotNull(next);
            Assert.Equal(OperationOutcome.Completed, await next.WaitAsync(_timeout));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorkThatLeavesItsStepBehind_FailsOnceTheEngineHasStopped(bool throws)
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            IOException failure = new();
            Task<int>? abandoned = null;
            Task<OperationOutcome> run = _session.RunAsync(context =>
            {
                abandoned = context.StepAsync(OperationKind.Verification, held.RunAsync);
                return throws ? throw failure : Task.CompletedTask;
            });
            OperationStep step = await held.Started.WaitAsync(_timeout);

            Assert.Equal(OperationState.Cancelling, State);
            Assert.True(step.CancellationToken.IsCancellationRequested);
            Assert.Equal(OperationOutcome.NotStarted, await RunStepAsync(_ => Task.FromResult(1)).WaitAsync(_timeout));

            held.Finish(1);
            Assert.Equal(OperationOutcome.Failed, await run.WaitAsync(_timeout));
            Assert.Equal(OperationState.Failed, State);
            Assert.True(abandoned!.IsCanceled);
            if (throws)
            {
                Assert.Same(failure, _session.Current.Error);
            }
            else
            {
                Assert.IsType<InvalidOperationException>(_session.Current.Error);
            }
        });
    }

    [Fact]
    public void WorkWithoutAStep_PublishesNothing()
    {
        UiThreadSimulator.Run(async () =>
        {
            Assert.Equal(OperationOutcome.NotStarted, await _session.RunAsync(_ => Task.CompletedTask));
            Assert.Same(OperationSnapshot.Idle, _session.Current);

            await RunStepAsync(_ => Task.FromResult(1)).WaitAsync(_timeout);
            OperationSnapshot finished = _session.Current;
            _published.Clear();

            Assert.Equal(OperationOutcome.NotStarted, await _session.RunAsync(_ => Task.CompletedTask));
            Assert.Same(finished, _session.Current);
            Assert.Empty(_published);
        });
    }

    [Fact]
    public void PauseAndCancel_WithNothingRunning_DoNothing()
    {
        UiThreadSimulator.Run(async () =>
        {
            _session.TogglePause();
            _session.Cancel();
            Assert.Empty(_published);

            await RunStepAsync(_ => Task.FromResult(1)).WaitAsync(_timeout);
            OperationSnapshot finished = _session.Current;
            _session.TogglePause();
            _session.Cancel();

            Assert.Same(finished, _session.Current);
        });
    }

    [Fact]
    public void PauseAndCancel_BeforeTheFirstStep_DoNothing()
    {
        UiThreadSimulator.Run(async () =>
        {
            OperationOutcome outcome = await _session.RunAsync(async context =>
            {
                _session.TogglePause();
                _session.Cancel();
                await context.StepAsync(OperationKind.Verification, _ => Task.FromResult(1));
            }).WaitAsync(_timeout);

            Assert.Equal(OperationOutcome.Completed, outcome);
            AssertStates(OperationState.Running, OperationState.Completed);
        });
    }

    // The second case is an engine that finishes although it has already reported the pause.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PauseAtTheEndOfAStep_PausesTheNextStep(bool hasEngineReportedThePause)
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep copy = new();
            HeldStep verification = new();
            Task<OperationOutcome> run = RunTwoStepsAsync(copy, verification);
            OperationStep copyStep = await copy.Started.WaitAsync(_timeout);
            _time.Advance(TimeSpan.FromSeconds(4));

            _session.TogglePause();
            if (hasEngineReportedThePause)
            {
                await ReportAsync(copyStep, "paused", isPaused: true);
            }

            copy.Finish(1);
            OperationStep step = await verification.Started.WaitAsync(_timeout);

            Assert.Equal(OperationKind.Verification, _session.Current.Kind);
            Assert.Equal(OperationState.Pausing, State);
            Assert.True(step.PauseToken.IsPaused);

            await ReportAsync(step, "paused", isPaused: true);
            Assert.Equal(OperationState.Paused, State);
            _time.Advance(TimeSpan.FromSeconds(30));

            _session.TogglePause();
            Assert.Equal(OperationState.Running, State);
            _time.Advance(TimeSpan.FromSeconds(2));
            verification.Finish(1);

            Assert.Equal(OperationOutcome.Completed, await run.WaitAsync(_timeout));
            Assert.Equal(TimeSpan.FromSeconds(2), _session.Current.Elapsed);
        });
    }

    [Fact]
    public void Run_StaysActiveBetweenStepsAndEachStepStartsFresh()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep copy = new();
            HeldStep verification = new();
            Task<OperationOutcome> run = RunTwoStepsAsync(copy, verification);
            OperationStep copyStep = await copy.Started.WaitAsync(_timeout);
            _time.Advance(TimeSpan.FromSeconds(4));
            await ReportAsync(copyStep, new OperationProgress("copying", Drives: [Drive("ssd", 90)]));
            Assert.NotEmpty(_session.Current.Drives);

            copy.Finish(1);
            OperationStep verificationStep = await verification.Started.WaitAsync(_timeout);

            Assert.All(_published, snapshot => Assert.True(snapshot.IsActive));
            Assert.Equal(string.Empty, _session.Current.Progress.CurrentFile);
            Assert.Empty(_session.Current.Drives);
            Assert.Equal(TimeSpan.Zero, _session.Current.Elapsed);

            await ReportAsync(verificationStep, new OperationProgress("verifying", Drives: [Drive("nas", 40)]));
            Assert.Equal([Drive("nas", 40)], _session.Current.Drives);

            verification.Finish(1);
            Assert.Equal(OperationOutcome.Completed, await run.WaitAsync(_timeout));
        });
    }

    [Fact]
    public void Elapsed_ExcludesPausedTime()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);

            _time.Advance(TimeSpan.FromSeconds(2.2));
            _session.TogglePause();
            _time.Advance(TimeSpan.FromSeconds(10));
            await ReportAsync(step, "paused", isPaused: true);
            _time.Advance(TimeSpan.FromSeconds(10));
            _session.TogglePause();
            await AdvanceAsync(milliseconds: 2800);
            Assert.Equal(TimeSpan.FromSeconds(5), _session.Current.Elapsed);
            _time.Advance(TimeSpan.FromSeconds(0.2));
            held.Finish(1);
            await run.WaitAsync(_timeout);

            Assert.Equal(TimeSpan.FromSeconds(5.2), _session.Current.Elapsed);
        });
    }

    [Fact]
    public void Elapsed_IsRefreshedTwiceASecondUntilTheEnd()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);

            await AdvanceAsync(milliseconds: 499);
            Assert.Equal(TimeSpan.Zero, _session.Current.Elapsed);
            await AdvanceAsync(milliseconds: 1);
            Assert.Equal(TimeSpan.FromMilliseconds(500), _session.Current.Elapsed);
            await AdvanceAsync(milliseconds: 500);
            Assert.Equal(TimeSpan.FromMilliseconds(1000), _session.Current.Elapsed);

            _session.TogglePause();
            await ReportAsync(step, "paused", isPaused: true);
            OperationSnapshot paused = _session.Current;
            await AdvanceAsync(milliseconds: 5000);
            Assert.Same(paused, _session.Current);

            _session.TogglePause();
            await AdvanceAsync(milliseconds: 500);
            Assert.Equal(TimeSpan.FromMilliseconds(1500), _session.Current.Elapsed);

            held.Finish(1);
            await run.WaitAsync(_timeout);
            OperationSnapshot finished = _session.Current;
            await AdvanceAsync(milliseconds: 5000);

            Assert.Same(finished, _session.Current);
            Assert.Equal(0, _time.ActiveTimerCount);
        });
    }

    // The real timer fires on a pool thread, so this one does too.
    [Fact]
    public void Elapsed_IsRefreshedOnTheUiThreadAlsoWhileCancelling()
    {
        UiThreadSimulator.Run(async () =>
        {
            int uiThread = Environment.CurrentManagedThreadId;
            List<int> publishingThreads = new();
            _session.Changed += _ => publishingThreads.Add(Environment.CurrentManagedThreadId);
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            await held.Started.WaitAsync(_timeout);

            await Task.Run(() => _time.Advance(TimeSpan.FromMilliseconds(500)));
            Assert.Equal(TimeSpan.FromMilliseconds(500), _session.Current.Elapsed);

            _session.Cancel();
            await Task.Run(() => _time.Advance(TimeSpan.FromMilliseconds(500)));
            Assert.Equal(TimeSpan.FromMilliseconds(1000), _session.Current.Elapsed);
            Assert.Equal(OperationState.Cancelling, State);

            held.Finish(1);
            await run.WaitAsync(_timeout);
            Assert.All(publishingThreads, thread => Assert.Equal(uiThread, thread));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Elapsed_RefreshStopsAfterACancelOrAFailure(bool fails)
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new() { ObservesCancellation = true };
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            await held.Started.WaitAsync(_timeout);
            Assert.Equal(1, _time.ActiveTimerCount);

            if (fails)
            {
                held.Fail(new IOException());
            }
            else
            {
                _session.Cancel();
            }

            await run.WaitAsync(_timeout);
            Assert.Equal(0, _time.ActiveTimerCount);
        });
    }

    [Fact]
    public void TimeLeft_IsSmoothedAndHeldStillBetweenUpdates()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);

            async Task<double> ReportTimeLeftAsync(double seconds)
            {
                await ReportAsync(step, new OperationProgress("verifying", TimeLeft: TimeSpan.FromSeconds(seconds)));
                return _session.Current.Progress.TimeLeft.TotalSeconds;
            }

            Assert.Equal(0, await ReportTimeLeftAsync(0));
            Assert.Equal(100, await ReportTimeLeftAsync(100));
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(100, await ReportTimeLeftAsync(200));
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(143.75, await ReportTimeLeftAsync(200));

            held.Finish(1);
            await run.WaitAsync(_timeout);
        });
    }

    [Fact]
    public void Drives_AreMergedAcrossReportsAndRemovedByAnEmptyList()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            Task<OperationOutcome> run = RunStepAsync(held.RunAsync);
            OperationStep step = await held.Started.WaitAsync(_timeout);

            await ReportAsync(step, new OperationProgress(Drives: [Drive("ssd", 10)]));
            await ReportAsync(step, new OperationProgress(Drives: [Drive("nas", 20)]));
            await ReportAsync(step, new OperationProgress(Drives: [Drive("ssd", 30)]));
            Assert.Equal([Drive("ssd", 30), Drive("nas", 20)], _session.Current.Drives);

            await ReportAsync(step, new OperationProgress(Drives: null));
            Assert.Equal(2, _session.Current.Drives.Count);

            await ReportAsync(step, new OperationProgress(Drives: []));
            Assert.Empty(_session.Current.Drives);

            await ReportAsync(step, new OperationProgress(Drives: [Drive("nas", 40)]));
            Assert.Equal([Drive("nas", 40)], _session.Current.Drives);

            held.Finish(1);
            await run.WaitAsync(_timeout);
        });
    }

    [Fact]
    public void Run_WithoutAUiThread_Throws()
    {
        UiThreadSimulator.Run(async () =>
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => Task.Run(() => _session.RunAsync(_ => Task.CompletedTask)));

            Assert.Equal(OperationOutcome.Completed, await RunStepAsync(_ => Task.FromResult(1)).WaitAsync(_timeout));
        });
    }

    [Fact]
    public void Step_OutsideItsRunOrBesideAnotherStep_Throws()
    {
        UiThreadSimulator.Run(async () =>
        {
            HeldStep held = new();
            OperationRun? context = null;
            Task<OperationOutcome> run = _session.RunAsync(async current =>
            {
                context = current;
                await current.StepAsync(OperationKind.Verification, held.RunAsync);
            });
            await held.Started.WaitAsync(_timeout);

            Task<int> StartStepAsync() => context!.StepAsync(OperationKind.BackupCopy, _ => Task.FromResult(1));

            await Assert.ThrowsAsync<InvalidOperationException>(StartStepAsync);
            held.Finish(1);
            Assert.Equal(OperationOutcome.Completed, await run.WaitAsync(_timeout));

            await Assert.ThrowsAsync<InvalidOperationException>(StartStepAsync);
            Assert.Equal(OperationKind.Verification, _session.Current.Kind);
        });
    }

    [Fact]
    public void VerificationReport_KeepsEverythingTheScreenShows()
    {
        VerificationProgress report = new(
            CurrentFile: "DCIM/IMG_0001.CR3",
            ProcessedFiles: 3,
            TotalFiles: 12,
            ProcessedBytes: 300,
            TotalBytes: 1200,
            Phase: "Verifying",
            MegaBytesPerSecond: 250.5,
            EstimatedTimeRemaining: TimeSpan.FromSeconds(9),
            IsPaused: true,
            SourceTelemetry: new SourceTelemetryInfo("/card", "COMPLETE", 12, 1200, 0, "INDEXED", "HASHING", 25, 300, 1200, 206.3),
            DestinationTelemetries: [Telemetry("ssd", "VERIFYING", 181.7)]);

        OperationProgress progress = OperationProgress.From(report);

        Assert.Equal(
            new OperationProgress(
                CurrentFile: "DCIM/IMG_0001.CR3",
                Phase: OperationPhase.ProcessingFiles,
                FilesDone: 3,
                FilesTotal: 12,
                BytesDone: 300,
                BytesTotal: 1200,
                MegabytesPerSecond: 250.5,
                TimeLeft: TimeSpan.FromSeconds(9),
                IsPaused: true),
            progress with { Drives = null });
        Assert.Equal(
            [
                new DriveReading("card", "Card", "COMPLETE", 12, "HASHING", 206.3),
                new DriveReading("ssd", "Backup ssd", "COMPLETE", 12, "VERIFYING", 181.7)
            ],
            progress.Drives);
    }

    [Fact]
    public void CopyReport_IsConvertedToTheSharedForm()
    {
        CopyProgressInfo report = new(
            CurrentFileName: "IMG_0001.CR3",
            TotalBytes: 1200,
            CopiedBytes: 300,
            MegaBytesPerSecond: 90,
            EstimatedTimeRemaining: TimeSpan.FromSeconds(9),
            FilesCompleted: 3,
            TotalFiles: 12,
            CurrentFileBytes: 100,
            CurrentFileCopiedBytes: 40,
            IsPaused: true,
            DestinationTelemetries: [Telemetry("ssd", "WRITING", 90)]);

        OperationProgress progress = OperationProgress.From(report, new Dictionary<string, string> { ["/mnt/ssd"] = "Studio SSD" });

        Assert.Equal(
            new OperationProgress(
                CurrentFile: "IMG_0001.CR3",
                Phase: OperationPhase.ProcessingFiles,
                FilesDone: 3,
                FilesTotal: 12,
                BytesDone: 300,
                BytesTotal: 1200,
                CurrentFileBytesDone: 40,
                CurrentFileBytesTotal: 100,
                MegabytesPerSecond: 90,
                TimeLeft: TimeSpan.FromSeconds(9),
                IsPaused: true),
            progress with { Drives = null });
        Assert.Equal([new DriveReading("ssd", "Studio SSD", "COMPLETE", 12, "WRITING", 90)], progress.Drives);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(12, true)]
    public void ReportWithoutDrives_RemovesThemOnlyOnceFilesAreProcessed(int totalFiles, bool removesDrives)
    {
        VerificationProgress report = new("", 0, totalFiles, 0, 0, "Phase");

        Assert.Equal(removesDrives, OperationProgress.From(report).Drives is { Count: 0 });
        Assert.Equal(!removesDrives, OperationProgress.From(report).Drives is null);
    }

    private static DriveReading Drive(string id, double speed) =>
        new(id, $"Backup {id}", "COMPLETE", 12, "VERIFYING", speed);

    private static DestinationTelemetryInfo Telemetry(string id, string workStatus, double speed) => new(
        DestinationId: id,
        DestinationName: $"Backup {id}",
        RootPath: "/mnt/" + id,
        ScanStatus: "COMPLETE",
        ScanFilesCount: 12,
        ScanBytesCount: 1200,
        ScanSpeed: 0,
        IndexStatus: "INDEXED",
        VerifyStatus: workStatus,
        Percentage: 25,
        VerifiedFiles: 3,
        TotalFiles: 12,
        BytesRead: 300,
        SpeedMbPerSec: speed,
        StatusText: string.Empty);

    private static void PostReport(OperationStep step, string phase, bool isPaused) =>
        step.Report<OperationProgress>(progress => progress).Report(new OperationProgress(phase, IsPaused: isPaused));

    private async Task ReportAsync(OperationStep step, string phase, bool isPaused)
    {
        await ReportAsync(step, new OperationProgress(phase, IsPaused: isPaused));
        Assert.Equal(phase, _session.Current.Progress.CurrentFile);
    }

    private static async Task ReportAsync(OperationStep step, OperationProgress progress)
    {
        step.Report<OperationProgress>(value => value).Report(progress);

        // The report was queued to the UI thread first, so it has been applied once this returns there.
        await Task.Yield();
    }

    private async Task AdvanceAsync(int milliseconds)
    {
        _time.Advance(TimeSpan.FromMilliseconds(milliseconds));
        await Task.Yield();
    }

    private async Task PauseAsync(OperationStep step)
    {
        _session.TogglePause();
        await ReportAsync(step, "paused", isPaused: true);
        Assert.Equal(OperationState.Paused, State);
    }

    private Task<OperationOutcome> RunStepAsync(Func<OperationStep, Task<int>> work) =>
        _session.RunAsync(context => context.StepAsync(OperationKind.Verification, work));

    private Task<OperationOutcome> RunTwoStepsAsync(HeldStep copy, HeldStep verification) =>
        _session.RunAsync(async context =>
        {
            await context.StepAsync(OperationKind.BackupCopy, copy.RunAsync);
            await context.StepAsync(OperationKind.Verification, verification.RunAsync);
        });

    private void AssertStates(params OperationState[] expected) =>
        Assert.Equal(expected, _published.Select(snapshot => snapshot.State));

    /// <summary>
    /// Engine work that runs until the test ends it.
    /// </summary>
    private sealed class HeldStep
    {
        private readonly TaskCompletionSource<OperationStep> _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<int> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<OperationStep> Started => _started.Task;

        public int ThreadId { get; private set; }

        public bool ObservesCancellation { get; init; }

        public Task<int> RunAsync(OperationStep step)
        {
            ThreadId = Environment.CurrentManagedThreadId;
            _started.SetResult(step);
            return _end.Task.WaitAsync(ObservesCancellation ? step.CancellationToken : CancellationToken.None);
        }

        public void Finish(int result) => _end.SetResult(result);

        public void Fail(Exception failure) => _end.SetException(failure);
    }
}
