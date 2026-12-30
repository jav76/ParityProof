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
            "High-speed boundary checksum verification. Validates file size and computes fast 64 KB xxHash3 checksums " +
            "at the start (head) and end (tail) of each file (128 KB total read per file). Detects truncated files, " +
            "missing metadata, and transfer cutoffs with minimal disk reads."),
        new(
            VerificationMode.Deep,
            "Reads samples from the whole length of every file",
            "Dynamic scale-adaptive multi-point sampling. Reads 100% of files under 4 MB sequentially. For RAW photos " +
            "(4-128 MB), samples head, tail, and three 256 KB interior slices at 25%, 50%, and 75%. For video files " +
            "(>128 MB), samples head, tail, and seven 1 MB interior slices from 10% to 90%. Catches interior write " +
            "corruptions and bit rot while saving 95% to 99.9% of full disk I/O."),
        new(
            VerificationMode.Full,
            "Reads every file completely",
            "Exhaustive bit-for-bit sequential verification. Reads 100% of every file from start to finish using " +
            "asynchronous 4 MB double-buffering and xxHash3 to guarantee complete archival integrity. Uses fast-path " +
            "candidate qualification and early 64 KB head aborts to minimize redundant reads on mismatches.")
    ];

    public string Name => MainViewModel.FormatScanMode(Mode);
}
