using System;
using System.IO;

namespace ParityProof.Engine.IO;

/// <summary>
/// Recognizes folders that a sandboxed app reaches only through the document portal (a FUSE file system).
/// Asking Linux to drop a file from memory has no effect on the real drive there, so a check could read a stale copy.
/// </summary>
public static class DocumentPortal
{
    public static bool Contains(string? path)
    {
        // A path with a null character cannot be opened, and Path.GetFullPath rejects it.
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(path) || path.Contains('\0'))
        {
            return false;
        }

        string[] parts = RealPath.Resolve(path.Trim())
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        // Inside a Flatpak sandbox, /run/user/<uid>/doc is a link to /run/flatpak/doc.
        return parts is ["run", "user", _, "doc", ..] or ["run", "flatpak", "doc", ..];
    }
}
