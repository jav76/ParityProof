using CommunityToolkit.Mvvm.ComponentModel;
using ParityProof.App.Operations;
using ParityProof.Core.Models;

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

    public void Update(SourceTelemetryInfo info) =>
        Update(info.ScanStatus, info.ScanFilesCount, info.HashStatus, info.SpeedMbPerSec);

    public void Update(DestinationTelemetryInfo info) =>
        Update(info.ScanStatus, info.ScanFilesCount, info.VerifyStatus, info.SpeedMbPerSec);

    public void Update(DriveReading reading) =>
        Update(reading.ScanStatus, reading.FilesFound, reading.WorkStatus, reading.MegabytesPerSecond);

    private void Update(string scanStatus, int scannedFiles, string workStatus, double speedMbPerSec)
    {
        ActivityText = (scanStatus, workStatus) switch
        {
            ("PAUSED", _) or (_, "PAUSED") => "Paused",
            (_, "HASHING" or "READING") => "Reading",
            (_, "VERIFYING") => "Checking",
            (_, "WRITING") => "Writing",
            (_, "COMPLETE" or "VERIFIED") => "Finished",
            ("SCANNING", _) when scannedFiles > 0 => $"Scanning, {scannedFiles:N0} files found",
            ("SCANNING", _) => "Scanning",
            _ => "Waiting"
        };

        // Scans report how fast files are discovered and copies report one speed for the whole batch. Neither is
        // the speed of this drive.
        bool isMeasured = workStatus is "HASHING" or "VERIFYING" && scanStatus != "PAUSED";
        SpeedText = isMeasured ? $"{speedMbPerSec:F1} MB/s" : string.Empty;
    }
}
