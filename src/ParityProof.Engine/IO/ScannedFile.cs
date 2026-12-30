using System.IO;
using ParityProof.Core.Models;

namespace ParityProof.Engine.IO;

internal static class ScannedFile
{
    /// <summary>
    /// Call this after a file is hashed. A file that was cut off since the scan would otherwise be compared, and its
    /// hash stored, as if it were the complete file.
    /// </summary>
    public static void ThrowIfSizeChanged(MediaFile file)
    {
        if (new FileInfo(file.FullPath).Length != file.FileLength)
        {
            throw new IOException($"The size of '{file.FullPath}' changed after the scan.");
        }
    }
}
