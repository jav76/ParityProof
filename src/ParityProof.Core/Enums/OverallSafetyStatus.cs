namespace ParityProof.Core.Enums;

public enum OverallSafetyStatus
{
    SafeToFormat,
    PartiallyBackedUp,
    UnsafeToFormat,
    NoMediaFound,

    /// <summary>
    /// Every checked file is on every backup, but the file filter left out photos, videos or recordings.
    /// </summary>
    NotFullyChecked
}
