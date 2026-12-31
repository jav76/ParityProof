using System;
using Avalonia.Media;

namespace ParityProof.App.Tests;

/// <summary>
/// Measures how well colors can be read and told apart.
/// </summary>
internal static class ColorMeasurements
{
    // Machado, Oliveira and Fernandes (2009), full red (protan) and green (deutan) color blindness, linear RGB.
    private static readonly double[,] Protan =
    {
        { 0.152286, 1.052583, -0.204868 },
        { 0.114503, 0.786281, 0.099216 },
        { -0.003882, -0.048116, 1.051998 }
    };

    private static readonly double[,] Deutan =
    {
        { 0.367322, 0.860646, -0.227968 },
        { 0.280085, 0.672501, 0.047413 },
        { -0.011820, 0.042940, 0.968881 }
    };

    /// <summary>
    /// The WCAG contrast ratio, from 1 to 21.
    /// </summary>
    public static double Contrast(Color first, Color second)
    {
        if (first.A != byte.MaxValue || second.A != byte.MaxValue)
        {
            throw new ArgumentException($"{first} or {second} is partly transparent, so what shows depends on what is behind it");
        }

        double firstLuminance = Luminance(first);
        double secondLuminance = Luminance(second);
        return (Math.Max(firstLuminance, secondLuminance) + 0.05) / (Math.Min(firstLuminance, secondLuminance) + 0.05);
    }

    /// <summary>
    /// The distance in OKLab, times 100, for full color vision.
    /// </summary>
    public static double Distance(Color first, Color second) => Distance(ToLinear(first), ToLinear(second));

    /// <summary>
    /// The smaller of the distances that remain with red or with green color blindness.
    /// </summary>
    public static double ColorBlindDistance(Color first, Color second) => Math.Min(
        Distance(Simulate(first, Protan), Simulate(second, Protan)),
        Distance(Simulate(first, Deutan), Simulate(second, Deutan)));

    private static double Luminance(Color color)
    {
        double[] rgb = ToLinear(color);
        return (0.2126 * rgb[0]) + (0.7152 * rgb[1]) + (0.0722 * rgb[2]);
    }

    private static double[] Simulate(Color color, double[,] matrix)
    {
        double[] simulated = Multiply(matrix, ToLinear(color));
        return Array.ConvertAll(simulated, channel => Math.Clamp(channel, 0, 1));
    }

    private static double Distance(double[] first, double[] second)
    {
        double[] firstLab = ToOkLab(first);
        double[] secondLab = ToOkLab(second);
        double sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += Math.Pow(firstLab[i] - secondLab[i], 2);
        }

        return 100 * Math.Sqrt(sum);
    }

    private static double[] ToOkLab(double[] linearRgb)
    {
        double[] cones = Multiply(
            new[,]
            {
                { 0.4122214708, 0.5363325363, 0.0514459929 },
                { 0.2119034982, 0.6806995451, 0.1073969566 },
                { 0.0883024619, 0.2817188376, 0.6299787005 }
            },
            linearRgb);
        return Multiply(
            new[,]
            {
                { 0.2104542553, 0.7936177850, -0.0040720468 },
                { 1.9779984951, -2.4285922050, 0.4505937099 },
                { 0.0259040371, 0.7827717662, -0.8086757660 }
            },
            Array.ConvertAll(cones, Math.Cbrt));
    }

    private static double[] Multiply(double[,] matrix, double[] vector)
    {
        double[] result = new double[3];
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                result[row] += matrix[row, column] * vector[column];
            }
        }

        return result;
    }

    private static double[] ToLinear(Color color) => [ToLinear(color.R), ToLinear(color.G), ToLinear(color.B)];

    private static double ToLinear(byte channel)
    {
        double value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
