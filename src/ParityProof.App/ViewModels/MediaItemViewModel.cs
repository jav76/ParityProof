using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

public sealed class HashComparisonRowViewModel
{
    public string ChunkName { get; }
    public string SourceHashHex { get; }
    public string DestinationHashHex { get; }
    public StatusKind Result { get; }
    public string ResultText => Result switch
    {
        StatusKind.Verified => "Match",
        StatusKind.Corrupt => "Differs",
        StatusKind.Missing => "Missing",
        _ => "Not compared"
    };

    public bool IsMismatch => Result == StatusKind.Corrupt;
    public bool IsMatch => Result == StatusKind.Verified;
    public bool IsVisible { get; }

    public HashComparisonRowViewModel(
        string chunkName,
        ulong? sourceHash,
        ulong? destHash,
        MediaStatus destStatus,
        bool isRelevantForMode)
    {
        ChunkName = chunkName;
        SourceHashHex = sourceHash.HasValue ? $"0x{sourceHash.Value:X16}" : "None";
        DestinationHashHex = destHash.HasValue
            ? $"0x{destHash.Value:X16}"
            : (destStatus == MediaStatus.Missing ? "Missing" : "None");

        IsVisible = isRelevantForMode || sourceHash.HasValue || destHash.HasValue;

        if (sourceHash.HasValue && destHash.HasValue)
        {
            Result = sourceHash.Value == destHash.Value ? StatusKind.Verified : StatusKind.Corrupt;
        }
        else
        {
            Result = destStatus == MediaStatus.Missing ? StatusKind.Missing : StatusKind.NotChecked;
        }
    }
}

public sealed class DestinationComparisonViewModel
{
    private readonly List<HashComparisonRowViewModel> _rows = new();

    public string DestinationId { get; }
    public string DestinationName { get; }
    public MediaStatus Status { get; }
    public StatusKind StatusKind => Status.ToStatusKind();
    public string? MatchedFilePath { get; }
    public bool HasMatchedFilePath => !string.IsNullOrEmpty(MatchedFilePath);
    public string? FailureReason { get; }
    public bool HasFailureReason => !string.IsNullOrEmpty(FailureReason);

    public string HeadHashHex { get; }
    public string TailHashHex { get; }
    public string DeepHashHex { get; }
    public string FullHashHex { get; }

    public IReadOnlyList<HashComparisonRowViewModel> Rows => _rows;
    public bool HasChecksums { get; }
    public bool IsMatchedWithoutChecksums => Status == MediaStatus.Verified && !HasChecksums;

    public DestinationComparisonViewModel(
        FileMatchStatus matchStatus,
        MediaFile sourceFile,
        string? destinationName = null)
    {
        DestinationId = matchStatus.DestinationId;
        DestinationName = !string.IsNullOrWhiteSpace(destinationName)
            ? destinationName
            : matchStatus.DestinationId;
        Status = matchStatus.Status;
        MatchedFilePath = matchStatus.MatchedFilePath;
        FailureReason = matchStatus.FailureReason;

        HeadHashHex = matchStatus.DestinationHeadHash.HasValue
            ? $"0x{matchStatus.DestinationHeadHash.Value:X16}"
            : "None";
        TailHashHex = matchStatus.DestinationTailHash.HasValue
            ? $"0x{matchStatus.DestinationTailHash.Value:X16}"
            : "None";
        DeepHashHex = matchStatus.DestinationDeepHash.HasValue
            ? $"0x{matchStatus.DestinationDeepHash.Value:X16}"
            : "None";
        FullHashHex = matchStatus.DestinationFullHash.HasValue
            ? $"0x{matchStatus.DestinationFullHash.Value:X16}"
            : "None";

        HasChecksums = matchStatus.DestinationHeadHash.HasValue ||
            matchStatus.DestinationTailHash.HasValue ||
            matchStatus.DestinationDeepHash.HasValue ||
            matchStatus.DestinationFullHash.HasValue;

        bool hasSourceOrDestDeep = sourceFile.DeepHash.HasValue || matchStatus.DestinationDeepHash.HasValue;
        bool hasSourceOrDestFull = sourceFile.FullHash.HasValue || matchStatus.DestinationFullHash.HasValue;

        _rows.Add(new HashComparisonRowViewModel(
            "Head",
            sourceFile.HeadHash,
            matchStatus.DestinationHeadHash,
            matchStatus.Status,
            isRelevantForMode: true));

        _rows.Add(new HashComparisonRowViewModel(
            "Tail",
            sourceFile.TailHash,
            matchStatus.DestinationTailHash,
            matchStatus.Status,
            isRelevantForMode: true));

        if (hasSourceOrDestDeep)
        {
            _rows.Add(new HashComparisonRowViewModel(
                "Deep",
                sourceFile.DeepHash,
                matchStatus.DestinationDeepHash,
                matchStatus.Status,
                isRelevantForMode: true));
        }

        if (hasSourceOrDestFull)
        {
            _rows.Add(new HashComparisonRowViewModel(
                "Full",
                sourceFile.FullHash,
                matchStatus.DestinationFullHash,
                matchStatus.Status,
                isRelevantForMode: true));
        }
    }
}

public sealed partial class MediaItemViewModel : ViewModelBase
{
    private readonly List<DestinationComparisonViewModel> _destinationComparisons = new();

    public VerificationResultItem Item { get; }

    public string RelativePath => Item.SourceFile.RelativePath;
    public string FileName => Path.GetFileName(Item.SourceFile.FullPath);
    public string Extension => Path.GetExtension(Item.SourceFile.FullPath).ToUpperInvariant();
    public string Category => Item.SourceFile.Category.ToString();
    public string CategoryGlyph => Item.SourceFile.Category switch
    {
        MediaCategory.PhotoRaw => "📷",
        MediaCategory.PhotoStandard => "🖼️",
        MediaCategory.Video => "🎬",
        MediaCategory.Audio => "🎤",
        MediaCategory.Sidecar => "📄",
        _ => "📁"
    };

    public string CategoryColor => Item.SourceFile.Category switch
    {
        MediaCategory.PhotoRaw => "#F59E0B",
        MediaCategory.PhotoStandard => "#10B981",
        MediaCategory.Video => "#38BDF8",
        MediaCategory.Audio => "#A78BFA",
        MediaCategory.Sidecar => "#94A3B8",
        _ => "#64748B"
    };

    public string CategoryTooltip => Item.SourceFile.Category switch
    {
        MediaCategory.PhotoRaw => "RAW Photo",
        MediaCategory.PhotoStandard => "Standard Photo",
        MediaCategory.Video => "Video",
        MediaCategory.Audio => "Audio Recording",
        MediaCategory.Sidecar => "Metadata Sidecar",
        _ => "Other Media File"
    };

    public long FileLength => Item.SourceFile.FileLength;

    public string SizeFormatted
    {
        get
        {
            double mb = Item.SourceFile.FileLength / (1024.0 * 1024.0);
            return mb >= 1.0 ? $"{mb:F1} MB" : $"{Item.SourceFile.FileLength / 1024.0:F1} KB";
        }
    }

    public string StatusText => Item.OverallStatus switch
    {
        FileOverallStatus.Verified => "Verified",
        FileOverallStatus.Partial => "Partial",
        FileOverallStatus.Corrupt => "Corrupt",
        _ => "Missing"
    };

    public string DestinationSummary
    {
        get
        {
            List<string> parts = new();
            foreach (DestinationComparisonViewModel comp in _destinationComparisons)
            {
                parts.Add($"{comp.DestinationName}: {comp.Status}");
            }
            return string.Join(" | ", parts);
        }
    }

    public FileOverallStatus OverallStatus => Item.OverallStatus;
    public StatusKind StatusKind => Item.OverallStatus.ToStatusKind();
    public string FullPath => Item.SourceFile.FullPath;

    public string HeadHashHex => Item.SourceFile.HeadHash.HasValue ? $"0x{Item.SourceFile.HeadHash.Value:X16}" : "None";
    public string TailHashHex => Item.SourceFile.TailHash.HasValue ? $"0x{Item.SourceFile.TailHash.Value:X16}" : "None";
    public string DeepHashHex => Item.SourceFile.DeepHash.HasValue ? $"0x{Item.SourceFile.DeepHash.Value:X16}" : "None";
    public string FullHashHex => Item.SourceFile.FullHash.HasValue ? $"0x{Item.SourceFile.FullHash.Value:X16}" : "None";

    public bool HasDeepHash => Item.SourceFile.DeepHash.HasValue;
    public bool HasFullHash => Item.SourceFile.FullHash.HasValue;

    /// <summary>
    /// The result on every backup. Backups with a problem come first.
    /// </summary>
    public IReadOnlyList<DestinationComparisonViewModel> DestinationComparisons =>
        _destinationComparisons.OrderBy(comparison => comparison.Status switch
        {
            MediaStatus.Corrupt => 0,
            MediaStatus.Missing => 1,
            MediaStatus.Verified => 3,
            _ => 2
        }).ToList();

    public bool HasDestinations => _destinationComparisons.Count > 0;

    public MediaItemViewModel(
        VerificationResultItem item,
        IReadOnlyDictionary<string, string>? destinationNames = null)
    {
        Item = item;
        foreach (KeyValuePair<string, FileMatchStatus> kvp in item.DestinationStatuses)
        {
            string? destName = null;
            destinationNames?.TryGetValue(kvp.Key, out destName);
            _destinationComparisons.Add(new DestinationComparisonViewModel(kvp.Value, item.SourceFile, destName));
        }
    }
}
