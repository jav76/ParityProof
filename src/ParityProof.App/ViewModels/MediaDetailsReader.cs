using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using ParityProof.Core.Logging;
using ParityProof.Core.Models;
using ParityProof.Engine.IO;
using Serilog;

namespace ParityProof.App.ViewModels;

public sealed class MediaDetailsReader : IMediaDetailsReader
{
    private const int PREVIEW_WIDTH = 360;

    private static readonly ILogger _logger = AppLogger.ForContext<MediaDetailsReader>();

    public Task<ExifMetadataInfo> ReadMetadataAsync(string filePath, CancellationToken cancellationToken) =>
        Task.Run(() => ExifMetadataExtractor.ExtractMetadata(filePath), cancellationToken);

    public Task<Bitmap?> ReadPreviewAsync(string filePath, CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                Bitmap? embedded = DecodeEmbeddedPreview(filePath);
                if (embedded is not null)
                {
                    return embedded;
                }

                cancellationToken.ThrowIfCancellationRequested();
                return DecodeWholeFile(filePath);
            },
            cancellationToken);

    private static Bitmap? DecodeEmbeddedPreview(string filePath)
    {
        byte[]? imageBytes = ExifMetadataExtractor.ExtractThumbnailBytes(filePath);
        if (imageBytes is null)
        {
            return null;
        }

        try
        {
            using MemoryStream stream = new(imageBytes);
            return Bitmap.DecodeToWidth(stream, PREVIEW_WIDTH);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Embedded EXIF thumbnail decoding failed for {FilePath}; falling back to full stream decoding", filePath);
            return null;
        }
    }

    private static Bitmap? DecodeWholeFile(string filePath)
    {
        string extension = Path.GetExtension(filePath).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".tif" or ".tiff"))
        {
            return null;
        }

        try
        {
            using FileStream stream = new(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                4096,
                FileOptions.SequentialScan);
            return Bitmap.DecodeToWidth(stream, PREVIEW_WIDTH);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Direct stream image decoding failed for {FilePath}", filePath);
            return null;
        }
    }
}
