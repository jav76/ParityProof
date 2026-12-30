using System.Collections.Generic;

namespace ParityProof.Core.Models;

public sealed record FilterPreset(
    string Name,
    IReadOnlySet<string> Extensions,
    bool IncludeSidecars)
{
    public static readonly FilterPreset PhotosOnly = new(
        "Photos Only",
        MediaFileTypes.Combine(MediaFileTypes.RawPhotos, MediaFileTypes.StandardPhotos),
        IncludeSidecars: false);

    public static readonly FilterPreset PhotosAndVideos = new(
        "Photos and Videos",
        MediaFileTypes.Combine(
            MediaFileTypes.RawPhotos,
            MediaFileTypes.StandardPhotos,
            MediaFileTypes.Videos,
            MediaFileTypes.Audio),
        IncludeSidecars: false);

    public static readonly FilterPreset AllCameraMediaWithSidecars = new(
        "All Camera Media (with Sidecars)",
        MediaFileTypes.Combine(
            MediaFileTypes.RawPhotos,
            MediaFileTypes.StandardPhotos,
            MediaFileTypes.Videos,
            MediaFileTypes.Audio,
            MediaFileTypes.Sidecars),
        IncludeSidecars: true);
}
