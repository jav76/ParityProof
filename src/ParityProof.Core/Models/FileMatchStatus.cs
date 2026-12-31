using ParityProof.Core.Enums;

namespace ParityProof.Core.Models;

public sealed record FileMatchStatus(
    string DestinationId,
    string DestinationRootPath,
    MediaStatus Status,
    string? MatchedFilePath = null,
    string? FailureReason = null,
    ulong? DestinationHeadHash = null,
    ulong? DestinationTailHash = null,
    ulong? DestinationDeepHash = null,
    ulong? DestinationFullHash = null)
{
    /// <summary>
    /// A file on the same backup that has the path and size of the card file but other content, although another file
    /// there is a good copy. It is damaged, or another photo with the same name.
    /// </summary>
    public string? DifferingFilePath { get; init; }
}
