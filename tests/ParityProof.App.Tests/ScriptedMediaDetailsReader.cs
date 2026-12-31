using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;

namespace ParityProof.App.Tests;

/// <summary>
/// Finds no camera data and no preview, or keeps reading until the test ends it. Like a real decode, a read that is
/// kept going does not end when it is cancelled.
/// </summary>
internal sealed class ScriptedMediaDetailsReader : IMediaDetailsReader
{
    private readonly Dictionary<string, TaskCompletionSource<ExifMetadataInfo>> _metadata = new();
    private readonly Dictionary<string, TaskCompletionSource<Bitmap?>> _previews = new();

    public bool KeepReading { get; set; }

    /// <summary>
    /// Every file whose camera data was asked for, in that order.
    /// </summary>
    public List<string> Files { get; } = new();

    public Dictionary<string, CancellationToken> PreviewTokens { get; } = new();

    public void FinishMetadata(string filePath, ExifMetadataInfo metadata) => _metadata[filePath].SetResult(metadata);

    public void FinishPreview(string filePath, Bitmap? preview) => _previews[filePath].SetResult(preview);

    public void FailPreview(string filePath, Exception failure) => _previews[filePath].SetException(failure);

    public async Task<ExifMetadataInfo> ReadMetadataAsync(string filePath, CancellationToken cancellationToken)
    {
        Files.Add(filePath);
        if (!KeepReading)
        {
            await Task.Yield();
            return ExifMetadataInfo.Empty;
        }

        _metadata[filePath] = new TaskCompletionSource<ExifMetadataInfo>();
        return await _metadata[filePath].Task;
    }

    public async Task<Bitmap?> ReadPreviewAsync(string filePath, CancellationToken cancellationToken)
    {
        PreviewTokens[filePath] = cancellationToken;
        if (!KeepReading)
        {
            await Task.Yield();
            return null;
        }

        _previews[filePath] = new TaskCompletionSource<Bitmap?>();
        return await _previews[filePath].Task;
    }
}
