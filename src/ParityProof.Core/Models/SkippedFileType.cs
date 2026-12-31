using System.Linq;
using ParityProof.Core.Enums;

namespace ParityProof.Core.Models;

/// <param name="Extension">In lower case with its dot, or empty for files without an extension.</param>
public sealed record SkippedFileType(string Extension, int FileCount)
{
    public const long MAX_CAMERA_FILE_BYTES = 1024 * 1024;

    private const int MAX_EXTENSION_LENGTH = 10;

    /// <summary>
    /// Whether a file is larger than <see cref="MAX_CAMERA_FILE_BYTES"/>. A camera's own files are small, but Canon
    /// also keeps an interrupted video as ".dat".
    /// </summary>
    public bool HasLargeFiles { get; init; }

    /// <summary>
    /// Returns an empty string when the text after the last dot is just the end of a name, as in
    /// "2026.12.30 Anna and Bob".
    /// </summary>
    public static string NormalizeExtension(string extension) =>
        extension.Length is > 1 and <= MAX_EXTENSION_LENGTH && extension.Skip(1).All(char.IsLetterOrDigit)
            ? extension.ToLowerInvariant()
            : string.Empty;

    public string GetLabel() => Extension.Length == 0 ? "no extension" : Extension;

    /// <summary>
    /// Whether these are photos, videos or recordings, and not sidecars or a camera's own index files.
    /// </summary>
    public bool IsMedia() =>
        MediaFileTypes.GetCategory(Extension) is not (MediaCategory.Other or MediaCategory.Sidecar);

    /// <summary>
    /// Whether these can be photos, videos or recordings in a format that ParityProof does not know.
    /// </summary>
    public bool IsUnknown() =>
        MediaFileTypes.GetCategory(Extension) == MediaCategory.Other &&
        (HasLargeFiles || !MediaFileTypes.CameraFiles.Contains(Extension));

    public bool MayHoldMedia() => IsMedia() || IsUnknown();
}
