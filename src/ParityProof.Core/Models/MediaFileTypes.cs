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
        ".dcr", ".kdc");

    public static readonly IReadOnlySet<string> StandardPhotos = CreateSet(
        ".jpg", ".jpeg", ".heic", ".heif", ".hif", ".tif", ".tiff", ".png", ".webp", ".mpo", ".insp");

    public static readonly IReadOnlySet<string> Videos = CreateSet(
        ".mov", ".mp4", ".m4v", ".mxf", ".braw", ".r3d", ".crm", ".rmf", ".nev", ".ari", ".arx", ".avi", ".mts",
        ".m2ts", ".mpg", ".mpeg", ".mod", ".tod", ".3gp", ".insv", ".360");

    public static readonly IReadOnlySet<string> Sidecars = CreateSet(".xmp", ".thm", ".lrv");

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

        return Sidecars.Contains(extension) ? MediaCategory.Sidecar : MediaCategory.Other;
    }

    internal static IReadOnlySet<string> Combine(params IReadOnlySet<string>[] sets) =>
        CreateSet(sets.SelectMany(set => set).ToArray());

    private static HashSet<string> CreateSet(params string[] extensions) =>
        new(extensions, StringComparer.OrdinalIgnoreCase);
}
