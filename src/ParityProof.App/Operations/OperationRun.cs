using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Threading;
using ParityProof.Core.Utils;

namespace ParityProof.App.Operations;

/// <summary>
/// What the user started. Its steps share one cancel and one pause. All members are used on the UI thread, except
/// <see cref="PostReport"/>.
/// </summary>
public sealed class OperationRun
{
    private const int ELAPSED_REFRESH_INTERVAL_MS = 500;

    private readonly OperationSession _session;
    private readonly SynchronizationContext _uiContext;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly PauseTokenSource _pause = new();
    private readonly OrderedDictionary<string, DriveReading> _drives = new();

    private OperationStep? _activeStep;
    private Task _lastStepTask = Task.CompletedTask;
    private EtaSmoother _etaSmoother = new();
    private TimeSpan _elapsedBeforePause;
    private long? _clockStart;
    private bool _hasEnded;

    internal OperationRun(OperationSession session, SynchronizationContext uiContext, TimeProvider timeProvider)
    {
        _session = session;
        _uiContext = uiContext;
        _timeProvider = timeProvider;
    }

    internal bool HasStarted { get; private set; }

    internal bool HasActiveStep => _activeStep is not null;

    internal bool IsCancelRequested => _cancellation.IsCancellationRequested;

    private TimeSpan Elapsed => _elapsedBeforePause +
        (_clockStart is long start ? _timeProvider.GetElapsedTime(start) : TimeSpan.Zero);

    /// <summary>
    /// Runs engine work in the background and returns its result on the UI thread. Throws instead of returning
    /// once a cancel was requested, even if the work finished.
    /// </summary>
    public Task<T> StepAsync<T>(OperationKind kind, Func<OperationStep, Task<T>> work)
    {
        if (_hasEnded || _activeStep is not null)
        {
            throw new InvalidOperationException("A step can only start inside its run, after the previous step.");
        }

        Task<T> stepTask = RunStepAsync(kind, work);
        _lastStepTask = stepTask;
        return stepTask;
    }

    private async Task<T> RunStepAsync<T>(OperationKind kind, Func<OperationStep, Task<T>> work)
    {
        _cancellation.Token.ThrowIfCancellationRequested();

        OperationStep step = new(this, _cancellation.Token, _pause.Token);
        _activeStep = step;
        HasStarted = true;

        T result;
        try
        {
            StartMeasuring();
            _session.Publish(new OperationSnapshot(
                _pause.IsPaused ? OperationState.Pausing : OperationState.Running,
                kind,
                new OperationProgress(),
                [],
                TimeSpan.Zero,
                Error: null));

            TimeSpan interval = TimeSpan.FromMilliseconds(ELAPSED_REFRESH_INTERVAL_MS);
            using ITimer refreshTimer = _timeProvider.CreateTimer(
                _ => _uiContext.Post(_ => RefreshElapsed(step), null),
                state: null,
                interval,
                interval);
            result = await Task.Run(() => work(step)).ConfigureAwait(true);
        }
        finally
        {
            await WaitForQueuedReportsAsync().ConfigureAwait(true);
            _activeStep = null;
        }

        _cancellation.Token.ThrowIfCancellationRequested();
        return result;
    }

    internal void PostReport(OperationStep step, OperationProgress progress) =>
        _uiContext.Post(_ => ApplyReport(step, progress), null);

    internal void TogglePause()
    {
        OperationSnapshot current = _session.Current;
        if (current.State == OperationState.Running)
        {
            StopClock();
            _pause.Pause();
            _session.Publish(current with { State = OperationState.Pausing });
        }
        else if (current.State == OperationState.Paused)
        {
            // Resume first: a handler may pause again, and resuming after that would undo it.
            StartClock();
            _pause.Resume();
            _session.Publish(current with { State = OperationState.Running });
        }
    }

    internal void Cancel()
    {
        OperationSnapshot current = _session.Current;
        if (current.IsActive && current.State != OperationState.Cancelling)
        {
            // A confirmed cancel has to reach the engine even if a handler throws.
            try
            {
                _session.Publish(current with { State = OperationState.Cancelling });
            }
            finally
            {
                _pause.Resume();
                _cancellation.Cancel();
            }
        }
    }

    /// <summary>
    /// Stops a step that the work left behind, so that no engine keeps running after its run.
    /// </summary>
    internal async Task StopActiveStepAsync()
    {
        if (HasActiveStep)
        {
            Cancel();
            await _lastStepTask.ConfigureAwait(
                ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    internal TimeSpan End()
    {
        _hasEnded = true;
        _activeStep = null;
        StopClock();
        _cancellation.Dispose();
        return Elapsed;
    }

    private void ApplyReport(OperationStep step, OperationProgress progress)
    {
        if (_activeStep != step)
        {
            return;
        }

        OperationSnapshot current = _session.Current;
        _etaSmoother.RegisterSample(progress.TimeLeft);

        // A report queued before a pause, resume or cancel arrives after it, so it must not undo that request.
        bool hasReachedPause = progress.IsPaused && current.State == OperationState.Pausing;
        _session.Publish(current with
        {
            State = hasReachedPause ? OperationState.Paused : current.State,
            Progress = progress with { TimeLeft = _etaSmoother.CurrentEstimate },
            Drives = MergeDrives(current.Drives, progress.Drives)
        });
    }

    private IReadOnlyList<DriveReading> MergeDrives(
        IReadOnlyList<DriveReading> current,
        IReadOnlyList<DriveReading>? reported)
    {
        if (reported is null)
        {
            return current;
        }

        if (reported.Count == 0)
        {
            _drives.Clear();
        }

        // Backups scanned at the same time report one by one, so a missing backup has not gone away.
        foreach (DriveReading drive in reported)
        {
            _drives[drive.Id] = drive;
        }

        return _drives.Values.ToArray();
    }

    private void RefreshElapsed(OperationStep step)
    {
        if (_activeStep == step && _clockStart is not null)
        {
            _session.Publish(_session.Current with { Elapsed = Elapsed });
        }
    }

    // Reports use the same queue, so every report made before the work ended is applied before this returns.
    private Task WaitForQueuedReportsAsync()
    {
        TaskCompletionSource drained = new();
        _uiContext.Post(_ => drained.SetResult(), null);
        return drained.Task;
    }

    private void StartMeasuring()
    {
        long stepStart = _timeProvider.GetTimestamp();
        _etaSmoother = new EtaSmoother(
            timestampProviderMs: () => (long)_timeProvider.GetElapsedTime(stepStart).TotalMilliseconds);
        _drives.Clear();
        _elapsedBeforePause = TimeSpan.Zero;
        _clockStart = null;
        if (!_pause.IsPaused)
        {
            StartClock();
        }
    }

    private void StartClock() => _clockStart = _timeProvider.GetTimestamp();

    private void StopClock()
    {
        _elapsedBeforePause = Elapsed;
        _clockStart = null;
    }
}
