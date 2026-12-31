using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The photos are twice as wide as high and their embedded previews are 4:3, which shows where a preview came from.
/// </summary>
public sealed class MediaDetailsReaderTests : IDisposable
{
    private static readonly PixelSize FromPhoto = new(360, 180);
    private static readonly PixelSize FromEmbeddedPreview = new(360, 270);

    private readonly string _rootDir = Directory.CreateTempSubdirectory("ParityProof_Details_").FullName;
    private readonly MediaDetailsReader _reader = new();

    [AvaloniaFact]
    public async Task PhotoWithoutAnEmbeddedPreview_IsDecodedItself()
    {
        Assert.Equal(FromPhoto, await ReadPreviewSizeAsync("IMG_0001.JPG", TestImages.Create(800, 400)));
    }

    [AvaloniaFact]
    public async Task PhotoWithAnEmbeddedPreview_UsesIt()
    {
        byte[] photo = CreatePhotoWithCameraData(TestImages.Create(40, 30));

        Assert.Equal(FromEmbeddedPreview, await ReadPreviewSizeAsync("IMG_0001.JPG", photo));
    }

    [AvaloniaFact]
    public async Task PhotoWithADamagedEmbeddedPreview_IsDecodedItself()
    {
        byte[] photo = CreatePhotoWithCameraData(new byte[100]);

        Assert.Equal(FromPhoto, await ReadPreviewSizeAsync("IMG_0001.JPG", photo));
    }

    [AvaloniaFact]
    public async Task RawFile_UsesItsEmbeddedPreview()
    {
        byte[] raw = CreateCameraData(TestImages.Create(40, 30));

        Assert.Equal(FromEmbeddedPreview, await ReadPreviewSizeAsync("IMG_0001.CR2", raw));
    }

    [AvaloniaFact]
    public async Task FileThatIsNotAPhoto_IsNotDecoded()
    {
        Assert.Null(await ReadPreviewSizeAsync("CLIP_0001.MP4", TestImages.Create(800, 400)));
    }

    [AvaloniaFact]
    public async Task MissingFile_HasNoDetails()
    {
        string filePath = Path.Combine(_rootDir, "IMG_0001.JPG");

        Assert.Null(await _reader.ReadPreviewAsync(filePath, CancellationToken.None));
        Assert.False((await _reader.ReadMetadataAsync(filePath, CancellationToken.None)).HasExif);
    }

    [AvaloniaFact]
    public async Task CameraData_IsRead()
    {
        string filePath = Path.Combine(_rootDir, "IMG_0001.CR2");
        File.WriteAllBytes(filePath, CreateCameraData(new byte[100]));

        ExifMetadataInfo metadata = await _reader.ReadMetadataAsync(filePath, CancellationToken.None);

        Assert.True(metadata.HasExif);
        Assert.Equal("Cam", metadata.CameraMake);
    }

    [AvaloniaFact]
    public async Task CancelledRead_DoesNotStart()
    {
        string filePath = Path.Combine(_rootDir, "IMG_0001.JPG");
        TestImages.Save(filePath, 800, 400);
        CancellationToken cancelled = new(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _reader.ReadPreviewAsync(filePath, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _reader.ReadMetadataAsync(filePath, cancelled));
    }

    public void Dispose() => Directory.Delete(_rootDir, recursive: true);

    private async Task<PixelSize?> ReadPreviewSizeAsync(string fileName, byte[] content)
    {
        string filePath = Path.Combine(_rootDir, fileName);
        File.WriteAllBytes(filePath, content);
        using Bitmap? preview = await _reader.ReadPreviewAsync(filePath, CancellationToken.None);
        return preview?.PixelSize;
    }

    private static byte[] CreatePhotoWithCameraData(byte[] embeddedPreview)
    {
        byte[] photo = TestImages.Create(800, 400);
        byte[] cameraData = CreateCameraData(embeddedPreview);
        byte[] segmentLength = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(segmentLength, (ushort)(2 + 6 + cameraData.Length));
        return [.. photo[..2], 0xFF, 0xE1, .. segmentLength, .. "Exif\0\0"u8, .. cameraData, .. photo[2..]];
    }

    /// <summary>
    /// The TIFF structure that raw files start with and that photos hold in their Exif segment.
    /// </summary>
    private static byte[] CreateCameraData(byte[] embeddedPreview)
    {
        const uint PREVIEW_OFFSET = 64;
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("II*\0"u8);
        writer.Write(8u);

        writer.Write((ushort)3);
        WriteEntryHeader(writer, 0x010F, 2, 4);
        writer.Write("Cam\0"u8);
        WriteEntryHeader(writer, 0x0201, 4, 1);
        writer.Write(PREVIEW_OFFSET);
        WriteEntryHeader(writer, 0x0202, 4, 1);
        writer.Write((uint)embeddedPreview.Length);
        writer.Write(0u);

        writer.Write(new byte[PREVIEW_OFFSET - stream.Length]);
        writer.Write(embeddedPreview);
        return stream.ToArray();
    }

    private static void WriteEntryHeader(BinaryWriter writer, ushort tag, ushort type, uint count)
    {
        writer.Write(tag);
        writer.Write(type);
        writer.Write(count);
    }
}
