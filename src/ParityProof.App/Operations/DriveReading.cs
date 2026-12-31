namespace ParityProof.App.Operations;

/// <summary>
/// What one drive is doing, as last reported by the engine.
/// </summary>
public sealed record DriveReading(
    string Id,
    string Name,
    string ScanStatus,
    int FilesFound,
    string WorkStatus,
    double MegabytesPerSecond)
{
    public const string CARD_ID = "card";

    public bool IsCard => Id == CARD_ID;

    /// <summary>
    /// Tells if the speed is the one of this drive. Scans report how fast files are discovered, and copies report one
    /// speed for the whole batch.
    /// </summary>
    public bool IsSpeedMeasured => WorkStatus is "HASHING" or "VERIFYING" && ScanStatus != "PAUSED";
}
