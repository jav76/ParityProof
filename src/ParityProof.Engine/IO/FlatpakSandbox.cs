using System;
using System.Collections.Generic;
using System.IO;
using ParityProof.Platform.Diagnostics;

namespace ParityProof.Engine.IO;

/// <summary>
/// Recognizes folders that exist only inside the running Flatpak sandbox. A sandbox lets the app create almost any
/// folder it cannot see on the computer, but in memory: a backup written there is gone once the app closes.
/// </summary>
public static class FlatpakSandbox
{
    private const string SANDBOX_INFO_PATH = "/.flatpak-info";
    private const string MOUNTS_PATH = "/proc/self/mountinfo";
    private const string APP_DATA_FOLDER = "/io.github.jav76.ParityProof/";
    private const string REMOVABLE_DRIVES_FOLDER = "/run/media";
    private const int MOUNT_ROOT_FIELD = 3;
    private const int MOUNT_POINT_FIELD = 4;
    private const int OPTIONAL_FIELDS_START = 6;

    private static readonly string[] _driveFolders = ["/media", REMOVABLE_DRIVES_FOLDER, "/mnt"];

    private static readonly bool _isActive = OperatingSystem.IsLinux() && File.Exists(SANDBOX_INFO_PATH);

    /// <summary>
    /// Also true for a missing folder, if the sandbox would keep it to itself once it is created.
    /// </summary>
    public static bool KeepsToItself(string? path) =>
        _isActive &&
        !string.IsNullOrWhiteSpace(path) &&
        !path.Contains('\0') &&
        IsOnPrivateMount(RealPath.Resolve(path.Trim()), File.ReadLines(MOUNTS_PATH));

    internal static bool IsOnPrivateMount(string realPath, IEnumerable<string> mounts)
    {
        string closestMountPoint = string.Empty;
        bool isPrivate = true;
        foreach (string mount in mounts)
        {
            // The number of fields before the separator varies; the file system type is the first one after it.
            string[] parts = mount.Split(" - ", 2);
            string[] fields = parts[0].Split(' ');
            if (parts.Length < 2 || fields.Length <= MOUNT_POINT_FIELD)
            {
                continue;
            }

            // A later mount on the same folder covers the earlier one.
            string mountPoint = StorageMediaDetector.UnescapeOctal(fields[MOUNT_POINT_FIELD]);
            if (mountPoint.Length >= closestMountPoint.Length && RealPath.IsSameOrInside(realPath, mountPoint))
            {
                closestMountPoint = mountPoint;
                isPrivate = MissesNewDrives(mountPoint, fields) ||
                    IsPrivate(mountPoint, fields[MOUNT_ROOT_FIELD], fileSystem: parts[1].Split(' ')[0]);
            }
        }

        return isPrivate;
    }

    // Without mount propagation (the default on Linux systems without systemd), a drive connected after the app started
    // stays invisible, and its empty mount folder on the system disk would pass as the backup. If the mount shows another
    // folder or a whole file system, a drive is already connected right there.
    private static bool MissesNewDrives(string mountPoint, string[] fields) =>
        Array.IndexOf(_driveFolders, mountPoint) >= 0 &&
        fields[MOUNT_ROOT_FIELD].EndsWith(mountPoint[mountPoint.LastIndexOf('/')..], StringComparison.Ordinal) &&
        !Array.Exists(
            fields[Math.Min(OPTIONAL_FIELDS_START, fields.Length)..],
            field => field.StartsWith("master:", StringComparison.Ordinal) ||
                field.StartsWith("shared:", StringComparison.Ordinal));

    private static bool IsPrivate(string mountPoint, string mountRoot, string fileSystem)
    {
        // The computer's own /run/media is in memory too. A folder missing from it is a drive that was unplugged.
        if (fileSystem == "tmpfs")
        {
            return mountPoint != REMOVABLE_DRIVES_FOLDER;
        }

        // Flatpak shows a folder of the app's own data as /var/tmp, and the computer's /var/tmp stays hidden.
        // Only the folder named after the app is certain: ~/.var/app itself can be on another disk.
        return $"{mountRoot}/".Contains(APP_DATA_FOLDER, StringComparison.Ordinal) &&
            !$"{mountPoint}/".Contains(APP_DATA_FOLDER, StringComparison.Ordinal);
    }
}
