using CommunityToolkit.Mvvm.ComponentModel;
using ParityProof.App.Operations;

namespace ParityProof.App.ViewModels;

/// <summary>
/// One drive taking part in the running operation: what it is doing, and its speed when that is measured.
/// </summary>
public sealed partial class DriveActivityViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _activityText = "Waiting";

    [ObservableProperty]
    private string _speedText = string.Empty;

    public DriveActivityViewModel(string id, string name)
    {
        Id = id;
        Name = name;
    }

    public string Id { get; }

    public string Name { get; }

    public void Update(DriveReading reading)
    {
        ActivityText = (reading.ScanStatus, reading.WorkStatus) switch
        {
            ("PAUSED", _) or (_, "PAUSED") => "Paused",
            (_, "HASHING" or "READING") => "Reading",
            (_, "VERIFYING") => "Checking",
            (_, "WRITING") => "Writing",
            (_, "COMPLETE" or "VERIFIED") => "Finished",
            ("SCANNING", _) when reading.FilesFound > 0 => $"Scanning, {reading.FilesFound:N0} files found",
            ("SCANNING", _) => "Scanning",
            _ => "Waiting"
        };
        SpeedText = reading.IsSpeedMeasured ? $"{reading.MegabytesPerSecond:F1} MB/s" : string.Empty;
    }
}
