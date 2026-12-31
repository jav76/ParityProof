using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;

namespace ParityProof.App.ViewModels;

public sealed partial class BackupDestinationViewModel : ViewModelBase
{
    private const double LOW_SPACE_USED_PERCENTAGE = 85;
    private const double CRITICAL_SPACE_USED_PERCENTAGE = 95;
    private const string NO_VOLUME_ID = "";

    private BackupFolder _folder = BackupFolder.NotConnected;
    private long _requiredBytes;
    private int _reading;

    [ObservableProperty]
    private string _id;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PathDescription))]
    private string _rootPath;

    // The drive of another folder says nothing about this one.
    partial void OnRootPathChanged(string value) => VolumeId = null;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private bool _isRequired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChecking))]
    [NotifyPropertyChangedFor(nameof(IsDifferentDrive))]
    [NotifyPropertyChangedFor(nameof(UnavailableText))]
    [NotifyPropertyChangedFor(nameof(PathDescription))]
    private BackupAvailability _availability = BackupAvailability.Checking;

    /// <summary>
    /// The drive that the backup is on. Empty when that drive has no ID, and null while nobody has looked yet.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PathDescription))]
    private string? _volumeId;

    /// <summary>
    /// Why a check could not start with this backup, or null.
    /// </summary>
    [ObservableProperty]
    private string? _problem;

    [ObservableProperty]
    private bool _isRenaming;

    [ObservableProperty]
    private string _newName = string.Empty;

    [ObservableProperty]
    private long _totalSpaceBytes;

    [ObservableProperty]
    private long _freeSpaceBytes;

    [ObservableProperty]
    private string _capacityFormatted = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpaceLevel))]
    private double _capacityUsedPercentage;

    [ObservableProperty]
    private bool _hasSpaceInfo;

    [ObservableProperty]
    private bool _hasCapacityWarning;

    [ObservableProperty]
    private string _capacityWarningText = string.Empty;

    public BackupDestinationViewModel(
        string id,
        string name,
        string rootPath,
        bool isEnabled = true,
        bool isRequired = true)
    {
        _id = id;
        _name = name;
        _rootPath = rootPath;
        _isEnabled = isEnabled;
        _isRequired = isRequired;
    }

    public bool IsChecking => Availability == BackupAvailability.Checking;

    public bool IsDifferentDrive => Availability == BackupAvailability.DifferentDrive;

    /// <summary>
    /// Null while the backup is connected or it is not known yet.
    /// </summary>
    public string? UnavailableText => Availability switch
    {
        BackupAvailability.NotConnected => "Not connected",
        BackupAvailability.DifferentDrive => "Different drive",
        BackupAvailability.Blocked => "Blocked by Flatpak",
        _ => null
    };

    public string PathDescription => Availability == BackupAvailability.Connected && VolumeId == NO_VOLUME_ID
        ? $"{RootPath}\nThis drive has no ID, so ParityProof cannot tell if another drive takes its place."
        : RootPath;

    public DriveSpaceLevel SpaceLevel => CapacityUsedPercentage switch
    {
        >= CRITICAL_SPACE_USED_PERCENTAGE => DriveSpaceLevel.Critical,
        >= LOW_SPACE_USED_PERCENTAGE => DriveSpaceLevel.Low,
        _ => DriveSpaceLevel.Normal
    };

    /// <summary>
    /// True until the last look at the folder is shown.
    /// </summary>
    internal bool IsBeingRead { get; private set; }

    /// <summary>
    /// The look at the folder that began last.
    /// </summary>
    internal Task LatestReading { get; set; } = Task.CompletedTask;

    /// <summary>
    /// Why the app must not use the folder, or an empty text.
    /// </summary>
    internal string BlockedReason { get; private set; } = string.Empty;

    /// <summary>
    /// Returns the number of this look at the folder. Only the latest one may be shown.
    /// </summary>
    internal int BeginReading()
    {
        IsBeingRead = true;
        return ++_reading;
    }

    internal bool IsLatestReading(int reading) => reading == _reading;

    /// <summary>
    /// Shows the result of the last look at the folder. The first drive found there is taken as the one to use.
    /// </summary>
    internal void Show(BackupFolder folder, string blockedReason)
    {
        IsBeingRead = false;
        if (Problem == BlockedReason && blockedReason != BlockedReason)
        {
            Problem = null;
        }

        BlockedReason = blockedReason;
        _folder = folder;
        if (blockedReason.Length > 0)
        {
            Availability = BackupAvailability.Blocked;
        }
        else if (!folder.IsConnected)
        {
            Availability = BackupAvailability.NotConnected;
        }
        else if (VolumeId is not null && VolumeId != (folder.VolumeId ?? NO_VOLUME_ID))
        {
            // Also when only one of the two has an ID. When a network share is not mounted, for example, its empty folder
            // is still there, on the drive of the computer.
            Availability = BackupAvailability.DifferentDrive;
        }
        else
        {
            VolumeId = folder.VolumeId ?? NO_VOLUME_ID;
            Availability = BackupAvailability.Connected;
        }

        ShowCapacity(isUsable: Availability == BackupAvailability.Connected);
    }

    /// <summary>
    /// Takes the different drive that was found last as the one to use from now on. If it is gone again, the backup
    /// stays with the drive that it had.
    /// </summary>
    [RelayCommand]
    internal void UseThisDrive()
    {
        if (!IsDifferentDrive)
        {
            return;
        }

        VolumeId = _folder.VolumeId ?? NO_VOLUME_ID;
        ShowCapacity(isUsable: true);
        Availability = BackupAvailability.Connected;
    }

    [RelayCommand]
    private void StartRenaming()
    {
        NewName = Name;
        IsRenaming = true;
    }

    /// <summary>
    /// Without a name, the backup goes back to the name of its folder.
    /// </summary>
    [RelayCommand]
    private void ApplyNewName()
    {
        if (IsRenaming)
        {
            IsRenaming = false;
            Name = CleanName(NewName) is { Length: > 0 } name ? name : GetFolderName(RootPath);
        }
    }

    [RelayCommand]
    private void CancelRenaming() => IsRenaming = false;

    // The name goes into lists and reports with one line per backup.
    internal static string CleanName(string? name) =>
        string.Concat((name ?? string.Empty).Select(character => char.IsControl(character) ? ' ' : character)).Trim();

    internal static string GetFolderName(string path) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    private void ShowCapacity(bool isUsable)
    {
        TotalSpaceBytes = _folder.TotalBytes;
        FreeSpaceBytes = _folder.FreeBytes;
        CapacityUsedPercentage = _folder.TotalBytes > 0
            ? Math.Max(0, _folder.TotalBytes - _folder.FreeBytes) / (double)_folder.TotalBytes * 100.0
            : 0;
        CapacityFormatted = $"{FormatBytes(_folder.FreeBytes)} free of {FormatBytes(_folder.TotalBytes)}";
        HasSpaceInfo = isUsable && _folder.TotalBytes > 0;
        UpdateCapacityWarning();
    }

    public void CheckRequiredSpace(long requiredBytes)
    {
        _requiredBytes = requiredBytes;
        UpdateCapacityWarning();
    }

    private void UpdateCapacityWarning()
    {
        if (HasSpaceInfo && _requiredBytes > FreeSpaceBytes)
        {
            HasCapacityWarning = true;
            CapacityWarningText = $"Insufficient space: needs {FormatBytes(_requiredBytes)}, only {FormatBytes(FreeSpaceBytes)} free";
        }
        else
        {
            HasCapacityWarning = false;
            CapacityWarningText = string.Empty;
        }
    }

    private static string FormatBytes(long bytes)
    {
        return bytes switch
        {
            >= 1024L * 1024 * 1024 * 1024 => $"{(bytes / (1024.0 * 1024 * 1024 * 1024)):F1} TB",
            >= 1024L * 1024 * 1024 => $"{(bytes / (1024.0 * 1024 * 1024)):F1} GB",
            >= 1024L * 1024 => $"{(bytes / (1024.0 * 1024)):F1} MB",
            >= 1024L => $"{(bytes / 1024.0):F0} KB",
            _ => $"{bytes} B"
        };
    }

    public BackupDestination ToModel()
    {
        return new BackupDestination(
            Id: Id,
            Name: Name,
            RootPath: RootPath,
            IsEnabled: IsEnabled,
            IsRequired: IsRequired);
    }
}
