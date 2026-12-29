using System;
using System.Threading;
using ParityProof.Core.Threading;

namespace ParityProof.App.Operations;

/// <summary>
/// What the engine work of one step needs: how to stop, how to pause and where to report.
/// </summary>
public sealed class OperationStep
{
    private readonly OperationRun _run;

    internal OperationStep(OperationRun run, CancellationToken cancellationToken, PauseToken pauseToken)
    {
        _run = run;
        CancellationToken = cancellationToken;
        PauseToken = pauseToken;
    }

    public CancellationToken CancellationToken { get; }

    public PauseToken PauseToken { get; }

    /// <summary>
    /// Reports may come from any thread. Those that arrive after the step has ended are ignored.
    /// </summary>
    public IProgress<T> Report<T>(Func<T, OperationProgress> convert) =>
        new Reporter<T>(value => _run.PostReport(this, convert(value)));

    // Progress<T> would post a second time, and its reports would then no longer arrive before the step ends.
    private sealed class Reporter<T> : IProgress<T>
    {
        private readonly Action<T> _report;

        public Reporter(Action<T> report)
        {
            _report = report;
        }

        public void Report(T value) => _report(value);
    }
}
