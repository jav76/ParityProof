using System.Collections.Generic;
using System.Linq;

namespace ParityProof.App.Tests;

/// <summary>
/// Something that is in sight only after scrolling, although the rules want it in sight at once. The tests check that
/// scrolling is enough, and that every limit is still needed.
/// </summary>
/// <param name="What">The accessible name of a button, or <see cref="FILES"/>.</param>
/// <param name="MinimumRows">Only for <see cref="FILES"/>: how many of them must be in sight without scrolling.</param>
internal sealed record KnownLimit(
    string What,
    WindowView View,
    string Reason,
    IReadOnlyList<string> Scenes,
    int MinimumRows = 0)
{
    public const string FILES = "Files";

    private const string VERDICT_FIRST =
        "Large text leaves no room for everything. The verdict, the strips and the next action come first, and the right " +
        "side scrolls to the rest.";

    public static IReadOnlyList<KnownLimit> All { get; } =
    [
        new(
            FILES,
            WindowView.SmallestWithLargeText,
            VERDICT_FIRST,
            [
                "live-problems", "paused", "cancel-question", "cancelling", "copying", "copy-stopped", "safe",
                "not-fully-checked", "unknown-types", "partial", "unsafe", "duplicates-scanning"
            ]),
        new(
            FILES,
            WindowView.LargeText,
            VERDICT_FIRST,
            [
                "live-problems", "paused", "cancel-question", "cancelling", "copying", "copy-stopped", "safe",
                "not-fully-checked", "unknown-types", "partial", "unsafe"
            ],
            MinimumRows: 2),
        new(
            WindowScenes.SCAN,
            WindowView.SmallestWithLargeText,
            VERDICT_FIRST,
            ["duplicates-not-scanned"]),
        new(
            WindowScenes.SCAN_AGAIN,
            WindowView.SmallestWithLargeText,
            VERDICT_FIRST,
            ["duplicates-found", "duplicates-hidden", "duplicates-none", "duplicates-no-media"]),
        new(WindowScenes.CLEAR_FILTER, WindowView.SmallestWithLargeText, VERDICT_FIRST, ["duplicates-hidden"]),
        new(WindowScenes.CLEAR_FILTER, WindowView.LargeText, VERDICT_FIRST, ["duplicates-hidden"])
    ];

    public static KnownLimit? Find(string what, WindowScene scene, WindowView view) =>
        All.SingleOrDefault(limit => limit.What == what && limit.View == view && limit.Scenes.Contains(scene.Name));
}
