namespace ParityProof.App.Operations;

/// <summary>
/// What the current step is doing. It decides what the reported numbers of files count.
/// </summary>
public enum OperationPhase
{
    Starting,
    WaitingForBackups,
    LookingForFiles,
    ProcessingFiles,
    LookingForDuplicates
}
