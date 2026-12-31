using System;
using System.Collections.Generic;
using System.Linq;
using ParityProof.Core.Enums;

namespace ParityProof.Core.Models;

/// <summary>
/// The file types ParityProof knows. The filter presets and the categories both come from these lists, so that a type
/// cannot be known to one of them and unknown to the other.
/// </summary>
public static class MediaFileTypes
{
    public static readonly IReadOnlySet<string> RawPhotos = CreateSet(
        ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".sr2", ".srf", ".raf", ".dng", ".rw2", ".raw", ".rwl",
        ".orf", ".ori", ".pef", ".srw", ".gpr", ".iiq", ".3fr", ".fff", ".x3f", ".mrw", ".mef", ".mos", ".erf",
        ".dcr", ".kdc", ".k25", ".dcs", ".drf", ".eip", ".cap", ".arq", ".ptx", ".bay", ".cs1", ".mdc");

    public static readonly IReadOnlySet<string> StandardPhotos = CreateSet(
        ".jpg", ".jpeg", ".jpe", ".heic", ".heif", ".hif", ".avif", ".tif", ".tiff", ".png", ".webp", ".gif", ".bmp",
        ".mpo", ".insp", ".jxl", ".jfif", ".jp2", ".j2k", ".jps");

    /// <summary>
    /// Includes ".rsv" (Sony) and ".trec" (GoPro): recordings that were interrupted and can often still be repaired.
    /// </summary>
    public static readonly IReadOnlySet<string> Videos = CreateSet(
        ".mov", ".mp4", ".m4v", ".mxf", ".braw", ".r3d", ".crm", ".rmf", ".nev", ".ari", ".arx", ".zraw", ".krw",
        ".cine", ".mlv", ".avi", ".mts", ".m2ts", ".m2t", ".ts", ".dv", ".mpg", ".mpeg", ".mod", ".tod", ".vob",
        ".wmv", ".3gp", ".3g2", ".insv", ".360", ".osv", ".kvar", ".vrw", ".dpx", ".rsv", ".trec", ".qt", ".mqv", ".m2v",
        ".vro", ".asf", ".divx", ".mkv", ".webm", ".flv", ".3gpp", ".264", ".h264", ".265", ".h265", ".hevc", ".dav");

    /// <summary>Voice memos and separate sound tracks, which exist nowhere but on the card.</summary>
    public static readonly IReadOnlySet<string> Audio = CreateSet(
        ".wav", ".bwf", ".rf64", ".w64", ".aif", ".aiff", ".aifc", ".caf", ".flac", ".dsf", ".dff", ".mp3", ".mp2",
        ".m4a", ".qta", ".aac", ".amr", ".awb", ".3ga", ".ogg", ".oga", ".opus", ".mka", ".wma", ".dss", ".ds2", ".dvf",
        ".msv");

    public static readonly IReadOnlySet<string> Sidecars = CreateSet(".xmp", ".aae", ".thm", ".lrv", ".lrf", ".srt");

    /// <summary>
    /// Indexes, settings and clip notes that cameras write next to the media. Only small files of these types can be
    /// ignored, see <see cref="SkippedFileType.HasLargeFiles"/>.
    /// </summary>
    public static readonly IReadOnlySet<string> CameraFiles = CreateSet(
        ".ctg", ".csd", ".cif", ".cpf", ".mif", ".sif", ".bdm", ".cpi", ".mpl", ".tdt", ".tid", ".bdt", ".bnp", ".inp",
        ".int", ".ind", ".bim", ".smi", ".ppn", ".xml", ".bin", ".dat", ".dsc", ".moi", ".pgi", ".tpl", ".ifo", ".bup",
        ".rmd", ".rtn", ".mrk", ".list", ".txt", ".url");

    public static MediaCategory GetCategory(string extension)
    {
        if (RawPhotos.Contains(extension))
        {
            return MediaCategory.PhotoRaw;
        }

        if (StandardPhotos.Contains(extension))
        {
            return MediaCategory.PhotoStandard;
        }

        if (Videos.Contains(extension))
        {
            return MediaCategory.Video;
        }

        if (Audio.Contains(extension))
        {
            return MediaCategory.Audio;
        }

        return Sidecars.Contains(extension) ? MediaCategory.Sidecar : MediaCategory.Other;
    }

    internal static IReadOnlySet<string> Combine(params IReadOnlySet<string>[] sets) =>
        CreateSet(sets.SelectMany(set => set).ToArray());

    private static HashSet<string> CreateSet(params string[] extensions) =>
        new(extensions, StringComparer.OrdinalIgnoreCase);
}
