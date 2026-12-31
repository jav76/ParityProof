using System;
using System.IO;

namespace ParityProof.Core.Utils;

/// <summary>
/// The folder for everything ParityProof stores about itself: the hash cache, the preferences and the logs.
/// </summary>
public static class AppDataFolder
{
    private const string FOLDER_NAME = "ParityProof";

    // Without DoNotVerify the result is empty when the user has no such folder yet, and files would end up in the
    // current directory.
    public static string FullPath => Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify),
        FOLDER_NAME);
}
