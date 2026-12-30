using System;

namespace ParityProof.Engine.Tests;

// Runs only where a test can take away its own access to a folder: not on Windows, and not as root.
public sealed class FolderPermissionTheoryAttribute : TheoryAttribute
{
    public FolderPermissionTheoryAttribute()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            Skip = "Needs Unix folder permissions and a user without administrator rights.";
        }
    }
}
