using System;
using System.Collections.Generic;

namespace ParityProof.App.Operations;

/// <summary>
/// Everything known about the current or last operation at one moment. Holds facts, not display text.
/// </summary>
/// <param name="Drives">One reading per drive, merged across the reports of the current step.</param>
/// <param name="Elapsed">
/// Time spent on the current step without pauses. Refreshed twice a second and once more at the end.
/// </param>
public sealed record OperationSnapshot(
    OperationState State,
    OperationKind? Kind,
    OperationProgress Progress,
    IReadOnlyList<DriveReading> Drives,
    TimeSpan Elapsed,
    Exception? Error)
{
    public static OperationSnapshot Idle { get; } =
        new(OperationState.Idle, null, new OperationProgress(), [], TimeSpan.Zero, null);

    public bool IsActive => State is OperationState.Running or OperationState.Pausing or OperationState.Paused or
        OperationState.Cancelling;
}
