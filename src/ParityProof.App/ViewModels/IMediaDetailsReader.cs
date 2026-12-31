using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Reads what the inspector shows of a media file. The work must not run on the calling thread, which is the UI thread.
/// </summary>
public interface IMediaDetailsReader
{
    Task<ExifMetadataInfo> ReadMetadataAsync(string filePath, CancellationToken cancellationToken);

    /// <summary>
    /// Returns null when the file has no picture that can be shown. The caller owns the bitmap, also when it was
    /// decoded after the cancellation.
    /// </summary>
    Task<Bitmap?> ReadPreviewAsync(string filePath, CancellationToken cancellationToken);
}
