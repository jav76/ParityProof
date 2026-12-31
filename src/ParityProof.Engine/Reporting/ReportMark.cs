using ParityProof.Core.Enums;

namespace ParityProof.Engine.Reporting;

/// <summary>
/// The shape and wording of a status, the same as in the app's Themes/StatusMark.axaml.
/// </summary>
internal sealed record ReportMark(string CssClass, string Label, string Shape)
{
    public const int WIDTH = 10;
    public const int HEIGHT = 16;

    public static ReportMark NotChecked { get; } = new("not-checked", "Not checked", "M0,7 H10 V9 H0 Z");

    public static ReportMark Verified { get; } = new("verified", "Verified", "M0,2 H10 V14 H0 Z");

    public static ReportMark Partial { get; } = new("partial", "Partial", "M0,2 H10 V14 H0 Z M5,3 V13 H9 V3 Z");

    public static ReportMark Missing { get; } = new("missing", "Missing", "M0,2 H2 V10 H8 V2 H10 V14 H0 Z");

    public static ReportMark Corrupt { get; } = new("corrupt", "Corrupt", "M0,0 H10 V5 L0,9 Z M10,8 V16 H0 V12 Z");

    public static ReportMark For(MediaStatus status) => status switch
    {
        MediaStatus.Verified => Verified,
        MediaStatus.Missing => Missing,
        MediaStatus.Corrupt => Corrupt,
        _ => NotChecked
    };

    public static ReportMark For(FileOverallStatus status) => status switch
    {
        FileOverallStatus.Verified => Verified,
        FileOverallStatus.Partial => Partial,
        FileOverallStatus.Missing => Missing,
        FileOverallStatus.Corrupt => Corrupt,
        _ => NotChecked
    };
}
