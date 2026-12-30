using ParityProof.Core.Enums;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Every status that the app can show for a file or for one of its backup copies.
/// </summary>
public enum StatusKind
{
    NotChecked,
    Verified,
    Partial,
    Missing,
    Corrupt
}

public static class StatusKindExtensions
{
    public static StatusKind ToStatusKind(this FileOverallStatus status) => status switch
    {
        FileOverallStatus.Verified => StatusKind.Verified,
        FileOverallStatus.Partial => StatusKind.Partial,
        FileOverallStatus.Missing => StatusKind.Missing,
        FileOverallStatus.Corrupt => StatusKind.Corrupt,
        _ => StatusKind.NotChecked
    };

    public static StatusKind ToStatusKind(this MediaStatus status) => status switch
    {
        MediaStatus.Verified => StatusKind.Verified,
        MediaStatus.Missing => StatusKind.Missing,
        MediaStatus.Corrupt => StatusKind.Corrupt,
        _ => StatusKind.NotChecked
    };
}
