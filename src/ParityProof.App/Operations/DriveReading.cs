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
    double MegabytesPerSecond);
