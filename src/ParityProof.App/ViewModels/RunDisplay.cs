namespace ParityProof.App.ViewModels;

/// <summary>
/// What the window says about the running operation at one moment. One value, so that its parts always fit together.
/// </summary>
/// <param name="Percentage">From 0 to 100, measured in bytes where they are known.</param>
/// <param name="IsIndeterminate">It is not known yet how much there is to do.</param>
/// <param name="CurrentItem">The file or folder being read. Empty when none is known.</param>
/// <param name="Totals">For example "19.00 GB of 57.00 GB. Running for 41 s."</param>
public sealed record RunDisplay(
    string Headline = "",
    string Status = "",
    double Percentage = 0,
    bool IsIndeterminate = false,
    bool IsPaused = false,
    bool CanPauseOrResume = false,
    string PauseButtonText = "Pause",
    string CurrentItemLabel = "",
    string CurrentItem = "",
    string Totals = "");
