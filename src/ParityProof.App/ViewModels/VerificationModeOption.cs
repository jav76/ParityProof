using System.Collections.Generic;
using ParityProof.Core.Enums;

namespace ParityProof.App.ViewModels;

/// <summary>
/// One of the verification modes the user can choose, from the fastest to the most thorough.
/// </summary>
public sealed record VerificationModeOption(VerificationMode Mode, string Summary, string Details)
{
    public static IReadOnlyList<VerificationModeOption> All { get; } =
    [
        new(
            VerificationMode.SuperFast,
            "Compares names and sizes only",
            "Checks only that each backup has a file with the same name and exact size. It does not read the files, so " +
            "it cannot find damage, or an older photo that happens to have the same name and size. Renamed copies show " +
            "as missing. Use it as a quick sanity check, and run Quick or a deeper mode before you format a card."),
        new(
            VerificationMode.Quick,
            "Reads the start and end of every file",
            "Compares the size of each file and the checksums of its first and last 64 KB. Finds copies that were cut off. It " +
            "does not read the middle of a file, so it cannot find damage there."),
        new(
            VerificationMode.Deep,
            "Reads samples throughout every file",
            "Compares the start, the end and samples in between: three of 256 KB for files up to 128 MB, and seven of 1 MB " +
            "for larger ones. Reads files under 4 MB completely. Finds more damage than Quick, but can miss damage that lies " +
            "between two samples."),
        new(
            VerificationMode.Full,
            "Reads every file completely",
            "Reads every file from start to end and compares the checksums. Finds damage anywhere in a file. Takes the longest.")
    ];

    public string Name => MainViewModel.FormatScanMode(Mode);
}
