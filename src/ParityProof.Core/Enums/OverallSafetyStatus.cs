namespace ParityProof.Core.Enums;

public enum OverallSafetyStatus
{
    SafeToFormat,
    PartiallyBackedUp,
    UnsafeToFormat,
    NoMediaFound,

    /// <summary>
    /// Every checked file is on every checked backup, but the file filter left out photos, videos or recordings, the
    /// card has files of an unknown type, or a backup was not connected.
    /// </summary>
    NotFullyChecked
}
