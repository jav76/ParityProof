using System;
using System.IO;

namespace ParityProof.Engine.Tests;

// On Windows, creating a symbolic link needs Developer Mode or a privilege that a CI service account does not have.
internal static class SymlinkSupport
{
    private static readonly Lazy<bool> _isAvailable = new(Probe);

    public static string? SkipReason => _isAvailable.Value ? null : "This account may not create symbolic links.";

    private static bool Probe()
    {
        // Linux and macOS never need a privilege for this, so a failure there must fail the tests, not skip them.
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        string link = Path.Combine(Path.GetTempPath(), "ParityProof_SymlinkProbe_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateSymbolicLink(link, Path.GetTempPath());
            Directory.Delete(link);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
