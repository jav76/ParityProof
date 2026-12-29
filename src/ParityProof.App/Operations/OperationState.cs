namespace ParityProof.App.Operations;

public enum OperationState
{
    Idle,
    Running,
    Pausing,
    Paused,
    Cancelling,
    Completed,
    Cancelled,
    Failed
}
