using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ParityProof.App.Tests;

/// <summary>
/// One state of the main window, how to get there, and what must be true in it at every size.
/// </summary>
/// <param name="Name">For file names and test names.</param>
/// <param name="Description">What the picture of this state shows.</param>
/// <param name="Headline">The large text that proves that the window is in this state.</param>
/// <param name="ShowAsync">Gets a window with a card and the backups "Studio SSD" and "Travel drive".</param>
internal sealed record WindowScene(string Name, string Description, string Headline, Func<MainWindowHarness, Task> ShowAsync)
{
    /// <summary>
    /// The accessible name of the one highlighted button, or null when nothing may be highlighted.
    /// </summary>
    public string? PrimaryAction { get; init; }

    /// <summary>
    /// The accessible names of the other buttons that must be in sight.
    /// </summary>
    public IReadOnlyList<string> Actions { get; init; } = [];

    public bool ListsFiles { get; init; }

    /// <summary>
    /// Every text that says that something is fine. A check or scan that has ended must stand behind each of them.
    /// </summary>
    public IReadOnlyList<string> Successes { get; init; } = [];

    /// <summary>
    /// The finished check says that the card can be formatted.
    /// </summary>
    public bool IsSafe { get; init; }
}
