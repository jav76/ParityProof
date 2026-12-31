namespace ParityProof.App.Preferences;

/// <summary>
/// Size in device-independent pixels, position in screen pixels. Both describe the window when it is not maximized.
/// </summary>
internal sealed record WindowPlacement(double? Width, double? Height, int? X, int? Y, bool? IsMaximized);
