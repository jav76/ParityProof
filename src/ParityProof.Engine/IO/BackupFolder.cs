using System;
using System.IO;
using ParityProof.Core.Interfaces;

namespace ParityProof.Engine.IO;

/// <summary>
/// What a look at the folder of a backup shows.
/// </summary>
/// <param name="VolumeId">Null when it is not known which drive the folder is on.</param>
/// <param name="TotalBytes">The size of the drive, or 0 when it is not known.</param>
public sealed record BackupFolder(bool IsConnected, string? VolumeId, long TotalBytes, long FreeBytes)
{
    public static BackupFolder NotConnected { get; } = new(IsConnected: false, VolumeId: null, TotalBytes: 0, FreeBytes: 0);

    /// <summary>
    /// Can block for as long as the drive takes to answer. For a server that is switched off, that can be minutes.
    /// </summary>
    public static BackupFolder Read(string path, IVolumeIdentifier volumeIdentifier)
    {
        if (!Directory.Exists(path))
        {
            return NotConnected;
        }

        string? volumeId = volumeIdentifier.GetVolumeId(RealPath.Resolve(path));
        try
        {
            // Outside Windows, this accepts any folder and describes the drive it is on.
            DriveInfo drive = new(OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(path))! : path);
            return new BackupFolder(IsConnected: true, volumeId, drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The drive can go away at any moment. Windows does not tell the space of a network share without a letter.
            return Directory.Exists(path)
                ? new BackupFolder(IsConnected: true, volumeId, TotalBytes: 0, FreeBytes: 0)
                : NotConnected;
        }
    }
}
