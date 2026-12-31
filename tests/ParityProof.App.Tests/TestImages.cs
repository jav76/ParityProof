using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;

namespace ParityProof.App.Tests;

internal static class TestImages
{
    public static byte[] Create(int width, int height)
    {
        using WriteableBitmap image = new(new PixelSize(width, height), new Vector(96, 96));
        using MemoryStream stream = new();
        image.Save(stream, new JpegBitmapEncoderOptions());
        return stream.ToArray();
    }

    public static void Save(string filePath, int width, int height) => File.WriteAllBytes(filePath, Create(width, height));
}
