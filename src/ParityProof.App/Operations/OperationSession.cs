using System;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.Core.Logging;
using Serilog;

namespace ParityProof.App.Operations;

/// <summary>
/// Owns the lifecycle of every operation, one run at a time. Use it on the UI thread. The rules are in
/// docs/adr/0001-operation-session.md.
/// </summary>
public sealed class OperationSession
{
    private static readonly ILogger _logger = AppLogger.ForContext<OperationSession>();

    private readonly TimeProvider _timeProvider;
    private OperationRun? _run;

    public OperationSession(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <remarks>
    /// A handler that pauses or cancels causes a nested event, which later handlers receive before the current one.
    /// </remarks>
    public event Action<OperationSnapshot>? Changed;

    public OperationSnapshot Current { get; private set; } = OperationSnapshot.Idle;

    /// <summary>
    /// Runs <paramref name="work"/> on the UI thread. It must apply its own results, because another operation can
    /// start as soon as the returned task completes. Exceptions end up in the outcome and the snapshot.
    /// </summary>
    public async Task<OperationOutcome> RunAsync(Func<OperationRun, Task> work)
    {
        SynchronizationContext uiContext = SynchronizationContext.Current ??
            throw new InvalidOperationException("Operations must be started on the UI thread.");

        if (_run is not null)
        {
            _logger.Warning("Ignoring a new operation while {Kind} is still {State}", Current.Kind, Current.State);
            return OperationOutcome.NotStarted;
        }

        OperationRun run = new(this, uiContext, _timeProvider);
        _run = run;
        OperationOutcome outcome;
        Exception? error = null;
        try
        {
            await work(run).ConfigureAwait(true);
            if (run.HasActiveStep)
            {
                throw new InvalidOperationException("The work returned without waiting for its step.");
            }

            outcome = (run.HasStarted, run.IsCancelRequested) switch
            {
                (false, _) => OperationOutcome.NotStarted,
                (_, true) => OperationOutcome.Cancelled,
                _ => OperationOutcome.Completed
            };
        }
        catch (OperationCanceledException) when (run.IsCancelRequested)
        {
            outcome = OperationOutcome.Cancelled;
        }
        catch (Exception ex)
        {
            outcome = OperationOutcome.Failed;
            error = ex;
        }

        await run.StopActiveStepAsync().ConfigureAwait(true);
        _run = null;
        TimeSpan elapsed = run.End();
        if (outcome != OperationOutcome.NotStarted)
        {
            // Work that throws before its first step is still a failure the user has to see.
            OperationSnapshot last = run.HasStarted ? Current : OperationSnapshot.Idle;
            LogEnd(outcome, last.Kind, elapsed, error);
            Publish(last with
            {
                State = GetEndState(outcome),
                Progress = last.Progress with { LiveResults = null },
                Elapsed = elapsed,
                Error = error
            });
        }

        return outcome;
    }

    /// <summary>
    /// Pauses or resumes the whole run. Does nothing while a pause is still taking effect.
    /// </summary>
    public void TogglePause() => _run?.TogglePause();

    public void Cancel() => _run?.Cancel();

    internal void Publish(OperationSnapshot snapshot)
    {
        Current = snapshot;
        Changed?.Invoke(snapshot);
    }

    private static OperationState GetEndState(OperationOutcome outcome) => outcome switch
    {
        OperationOutcome.Completed => OperationState.Completed,
        OperationOutcome.Cancelled => OperationState.Cancelled,
        _ => OperationState.Failed
    };

    private static void LogEnd(OperationOutcome outcome, OperationKind? kind, TimeSpan elapsed, Exception? error)
    {
        if (error is not null)
        {
            _logger.Error(error, "Operation {Kind} failed after {Elapsed:F1}s", kind, elapsed.TotalSeconds);
        }
        else if (outcome == OperationOutcome.Cancelled)
        {
            _logger.Information("Operation {Kind} cancelled by user after {Elapsed:F1}s", kind, elapsed.TotalSeconds);
        }
    }
}
