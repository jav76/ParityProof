using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ParityProof.Core.Interfaces;

namespace ParityProof.Platform.Diagnostics;

/// <summary>
/// Reads the ID that a volume got when it was formatted. It needs no admin rights on any platform.
/// </summary>
public sealed class VolumeIdentifier : IVolumeIdentifier
{
    private const string LINUX_MOUNTS_PATH = "/proc/self/mountinfo";
    private const string LINUX_IDS_FOLDER = "/dev/disk/by-uuid";
    private const int LINUX_MOUNT_POINT_FIELD = 4;
    private const int LINUX_DEVICE_FIELD = 1;

    private const int WINDOWS_PATH_LENGTH = 32768;

    private const ushort MAC_ATTRIBUTE_GROUPS = 5;
    private const uint MAC_VOLUME_INFO = 0x80000000;
    private const uint MAC_VOLUME_UUID = 0x00040000;
    private const int MAC_UUID_OFFSET = 4;
    private const int MAC_RESULT_LENGTH = 20;

    public string? GetVolumeId(string realPath)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                return FindLinuxDevice(realPath, File.ReadLines(LINUX_MOUNTS_PATH)) is string device
                    ? FindLinuxId(device, LINUX_IDS_FOLDER)
                    : null;
            }

            if (OperatingSystem.IsWindows())
            {
                return ReadWindowsId(realPath);
            }

            return OperatingSystem.IsMacOS() ? ReadMacId(realPath) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns what is mounted at the folder, such as "/dev/sdb1".
    /// </summary>
    internal static string? FindLinuxDevice(string realPath, IEnumerable<string> mounts)
    {
        string closestMountPoint = string.Empty;
        string? device = null;
        foreach (string mount in mounts)
        {
            // The number of fields before the separator varies.
            string[] parts = mount.Split(" - ", 2);
            string[] fields = parts[0].Split(' ');
            if (parts.Length < 2 || fields.Length <= LINUX_MOUNT_POINT_FIELD)
            {
                continue;
            }

            // A later mount on the same folder covers the earlier one.
            string mountPoint = StorageMediaDetector.UnescapeOctal(fields[LINUX_MOUNT_POINT_FIELD]);
            if (mountPoint.Length >= closestMountPoint.Length && StorageMediaDetector.IsUnderMountPoint(realPath, mountPoint))
            {
                closestMountPoint = mountPoint;
                device = parts[1].Split(' ').ElementAtOrDefault(LINUX_DEVICE_FIELD);
            }
        }

        return device;
    }

    /// <param name="idsFolder">Holds one link per volume, from its ID to its device.</param>
    internal static string? FindLinuxId(string device, string idsFolder)
    {
        // Network shares and folders in memory have a name here that is not a path.
        if (!Path.IsPathRooted(device) || !File.Exists(device) || !Directory.Exists(idsFolder))
        {
            return null;
        }

        string realDevice = FollowLinks(device);
        return new DirectoryInfo(idsFolder).EnumerateFileSystemInfos()
            .FirstOrDefault(link => FollowLinks(link.FullName) == realDevice)?.Name;
    }

    /// <summary>
    /// The result starts with its own length, then the 16 bytes of the UUID.
    /// </summary>
    internal static string? ReadMacUuid(ReadOnlySpan<byte> result)
    {
        if (result.Length < MAC_RESULT_LENGTH || BinaryPrimitives.ReadUInt32LittleEndian(result) != MAC_RESULT_LENGTH)
        {
            return null;
        }

        Guid uuid = new(result[MAC_UUID_OFFSET..MAC_RESULT_LENGTH], bigEndian: true);
        return uuid == Guid.Empty ? null : uuid.ToString("D").ToUpperInvariant();
    }

    // The serial number is 0 on volumes that have none.
    internal static string? FormatWindowsSerial(uint serial) => serial == 0 ? null : $"{serial >> 16:X4}-{serial & 0xFFFF:X4}";

    private static string FollowLinks(string path) =>
        File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;

    private static string? ReadWindowsId(string realPath)
    {
        // A drive can also be mounted in a folder of another drive, so the first letters of the path are not enough.
        char[] root = new char[WINDOWS_PATH_LENGTH];
        if (!GetVolumePathName(realPath, root, (uint)root.Length))
        {
            return null;
        }

        string volumeRoot = new string(root).TrimEnd('\0');
        if (volumeRoot.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(volumeRoot)!).DriveType == DriveType.Network)
        {
            return null;
        }

        return GetVolumeInformation(volumeRoot, null, 0, out uint serial, out _, out _, null, 0)
            ? FormatWindowsSerial(serial)
            : null;
    }

    private static string? ReadMacId(string realPath)
    {
        // The system gives the ID only for the folder that the volume is mounted at.
        DriveInfo? volume = DriveInfo.GetDrives()
            .Where(drive => StorageMediaDetector.IsUnderMountPoint(realPath, drive.Name))
            .MaxBy(drive => drive.Name.Length);
        if (volume is null || volume.DriveType == DriveType.Network)
        {
            return null;
        }

        MacAttributeList attributes = new()
        {
            GroupCount = MAC_ATTRIBUTE_GROUPS,
            Volume = MAC_VOLUME_INFO | MAC_VOLUME_UUID
        };
        byte[] result = new byte[MAC_RESULT_LENGTH];
        return GetMacAttributes(volume.Name, ref attributes, result, (nuint)result.Length, options: 0) == 0
            ? ReadMacUuid(result)
            : null;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(string fileName, [Out] char[] volumePathName, uint bufferLength);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(
        string rootPathName,
        [Out] char[]? volumeName,
        uint volumeNameSize,
        out uint volumeSerialNumber,
        out uint maximumComponentLength,
        out uint fileSystemFlags,
        [Out] char[]? fileSystemName,
        uint fileSystemNameSize);

    [DllImport("libSystem.dylib", SetLastError = true, EntryPoint = "getattrlist")]
    private static extern int GetMacAttributes(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref MacAttributeList attributes,
        [Out] byte[] result,
        nuint resultSize,
        uint options);

    [StructLayout(LayoutKind.Sequential)]
    private struct MacAttributeList
    {
        public ushort GroupCount;
        public ushort Reserved;
        public uint Common;
        public uint Volume;
        public uint Directory;
        public uint File;
        public uint Fork;
    }
}
