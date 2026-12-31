# 1. Run every operation through one session

- **Status:** Accepted
- **Date:** 2026-12-29
- **Issue:** [#42](https://github.com/jav76/ParityProof/issues/42), part of epic [#39](https://github.com/jav76/ParityProof/issues/39)

## Decision

One `OperationSession` owns the lifecycle of verification, the duplicate scan and the backup copy. A **run** is what the user started. It has one or more **steps**, and pause and cancel apply to the whole run. A backup copy is one run with two steps: copy, then verify.

```csharp
public sealed class OperationSession
{
    public OperationSnapshot Current { get; }
    public event Action<OperationSnapshot>? Changed;

    public Task<OperationOutcome> RunAsync(Func<OperationRun, Task> work);
    public void TogglePause();
    public void Cancel();
}

public sealed class OperationRun
{
    // Runs engine work in the background and returns its result on the UI thread.
    public Task<T> StepAsync<T>(OperationKind kind, Func<OperationStep, Task<T>> work);
}

public sealed class OperationStep
{
    public CancellationToken CancellationToken { get; }
    public PauseToken PauseToken { get; }
    public IProgress<T> Report<T>(Func<T, OperationProgress> convert);
}

public enum OperationOutcome { NotStarted, Completed, Cancelled, Failed }
```

A caller contains only its own work:

```csharp
private Task VerifyAsync() => _session.RunAsync(VerifyStepAsync);

private Task CopyMissingAsync() => _session.RunAsync(async run =>
{
    CopyBatchResult copied = await run.StepAsync(OperationKind.BackupCopy, step =>
        _mediaCopier.CopyMissingFilesAsync(files, targets,
            step.Report<CopyProgressInfo>(report => OperationProgress.From(report, backupNames)),
            step.CancellationToken, step.PauseToken));
    await VerifyStepAsync(run);
    ShowCopyFailures(copied);
});
```

## Why

`MainViewModel` writes the same lifecycle three times. Three faults were reproduced on `84e0ad6`:

| What happens | Result today |
| :--- | :--- |
| The user cancels just as a copy finishes | The cancel is ignored and the re-verification starts |
| The user pauses just as a copy finishes | The pause is dropped and the re-verification runs |
| A very short run ends before its last progress report is applied | "VERIFICATION IN PROGRESS" replaces the finished verdict, with nothing running |

The first two come from giving each half of the copy its own cancel and pause state. The third comes from progress reports that outlive their run.

## Rules

1. Only one run is active at a time. A second `RunAsync` returns `NotStarted` and changes nothing.
2. A run stays active between its steps, so nothing else can start in the gap.
3. `work` runs on the UI thread. Only the function passed to `StepAsync` runs in the background.
4. Results are applied inside `work`, while the run is still active. Applying them after `RunAsync` returns would let another operation start first.
5. A confirmed cancel always wins. `StepAsync` throws instead of returning a result, so nothing is applied and no later step starts.
6. A run counts as cancelled only if the user asked. Any other exception, including an unrequested `OperationCanceledException`, is a failure.
7. If `work` returns without starting a step, the outcome is `NotStarted` and no snapshot is published. Input checks can therefore live inside `work`.

## States

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Running: first step starts
    Running --> Pausing: TogglePause
    Pausing --> Paused: engine reports paused
    Paused --> Running: TogglePause
    Running --> Cancelling: Cancel
    Pausing --> Cancelling: Cancel
    Paused --> Cancelling: Cancel
    Running --> Completed: work returns
    Pausing --> Completed: work returns before the pause takes effect
    Running --> Failed: exception
    Pausing --> Failed: exception
    Cancelling --> Cancelled: work stops
    Cancelling --> Failed: other exception
    Completed --> Running: next run
    Cancelled --> Running: next run
    Failed --> Running: next run
```

Completed, Cancelled and Failed are the finished states. A new step keeps the Running or Pausing state it starts in, so a pause requested at the end of a copy pauses the verification.

## The five questions

### 1. What is in the snapshot?

`OperationSnapshot` is immutable and holds facts, not display text:

- **State**, and the **kind** of the current step.
- **Progress**: phase, current file, files and bytes done and total, bytes of the current file, speed, smoothed time left.
- **Drives**: one reading per drive, merged by ID across reports. A conversion returns `null` to keep the current rows and an empty list to remove them.
- **Live results** of a check, since #57. This is the one part that goes on changing, because results must not get lost when a snapshot is skipped. They never decide anything, and the last snapshot of a run has none.
- **Elapsed** time of the current step, without paused time.
- **Error**, when the run failed.

Titles, colors and button labels are worked out from the state and kind. The cancel confirmation stays in the view model, because it is a dialog and not an operation state. The safety verdict is never part of the snapshot.

### 2. How do the two progress types become one?

Each gets a conversion to `OperationProgress`, passed to `step.Report`. The session never sees `VerificationProgress` or `CopyProgressInfo`, and the engine does not change.

### 3. How is a chained operation expressed?

As two steps of one run, sharing one cancel and one pause. Each step resets progress, drives and elapsed time.

### 4. Where does the check for changed inputs live?

In the view model, next to the results it protects. The session knows nothing about inputs. `_verificationInputsVersion` is read before the step and compared once, where the results are applied. A run whose results are discarded still ends as Completed, and the verdict says that the inputs changed.

### 5. How does the session get back to the UI thread?

Through the `SynchronizationContext` that is current when `RunAsync` is called, and it throws if there is none. Avalonia supplies one in the app and `UiThreadSimulator` supplies one in tests, so no new interface is needed.

Before a step ends, the session waits for one callback of its own to go through the same queue. Every earlier report has then been applied, and later ones are ignored. Reports update progress, but only move the state from Pausing to Paused.

Time comes from a `TimeProvider`, so tests can control it. The session uses it to refresh the elapsed time while running.

## Alternatives

| Option | Pros | Cons | Design Considerations |
| :--- | :--- | :--- | :--- |
| **A: Smallest.** `RunAsync(kind, work)`, as sketched in #42 | • Fewest types<br>• Easy to learn | • Copy then verify is two runs, which keeps the cancel and pause faults<br>• Each caller must remember to leave the UI thread and check for cancel | • Rules 2 to 5 depend on every caller getting them right |
| **B: Most flexible.** A plan of step objects with typed inputs and outputs, a queue and observers | • New operations need no session change<br>• Could queue work later | • About one class per step for three callers<br>• Passing results between steps is awkward | • Builds a queue, while the epic keeps one operation at a time |
| **C: Runs with steps (chosen)** | • One line per engine call<br>• The session enforces rules 1 to 7<br>• Chaining is ordinary `await` | • Two small extra types<br>• Callers must apply results inside `work` | • Hides threads, tokens, timing and late reports<br>• No new interfaces or packages |

A variant of C, `RunAsync(kind, work, apply)`, is shorter for a single step but needs a second form for the copy.

## Evidence

A throwaway prototype of option C ran the real verifier and copier. It covered a copy with its re-verification, a refused second run, cancel and pause as a copy ends, late reports in every state, failures, and an exit without a step. All seven tests passed on one, two and four CPU cores. The ordering in question 5 also held on Avalonia's own dispatcher. The elapsed-time refresh and time smoothing were not prototyped.

## Consequences

- **Cancel at the last moment:** a verification that finishes just as the user cancels now ends as cancelled. Today its results are still shown.
- **Closing the window during a copy:** if the copy finishes while the confirmation is open, the window closes today before the re-verification has run. The run is now still active, so the confirmation stays open.
- **#41:** the leftover drive rows are already fixed and tested (PR #72). Record the two copy faults as known failures instead. The late-report fault depends on timing in the view model, so #43 tests it on the session.
- **#43:** fixes and tests the late-report fault. Its results may be applied only inside `work`.
- **#44:** its drive-row fix is already done. The percentage of a standalone scan changes from files to bytes, the same as during verification.
- **#45:** fixes the cancel and pause faults. If the card disappears between the copy and the verification, the run ends without a verdict, so the banner must say that the inputs changed.
