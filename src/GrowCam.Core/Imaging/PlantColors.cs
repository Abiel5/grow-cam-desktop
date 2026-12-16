using GrowCam.Core.Data;
using SkiaSharp;

namespace GrowCam.Core.Imaging;

/// <summary>What one plant area of a photo shows: the share of leaf, and how much of the leaf is yellow.</summary>
public readonly record struct PlantMeasure(double Canopy, double Yellow, int AreaPixels, int LeafPixels);

/// <summary>
/// Sorts pixels into leaf green, yellow and everything else by hue, saturation and value. The tent's
/// silver walls, black tubs and gray floor have little color and drop out. The limits were set on
/// photos from the tent: leaves have hues of about 85 to 130 degrees, cardboard about 33, the
/// green support stake about 160.
/// </summary>
public static class PlantColors
{
    /// <summary>Raised whenever the limits change, so that old measurements are made again.</summary>
    public const int Method = 1;

    /// <summary>The longer side the photo is measured at. Enough for leaf shares, and quick.</summary>
    public const int MeasureSize = 1200;

    private const double GreenHueLow = 65, GreenHueHigh = 150, GreenSaturation = 0.20, GreenValue = 0.12;
    private const double YellowHueLow = 40, YellowSaturation = 0.30, YellowValue = 0.25;

    public enum Kind
    {
        Other,
        Leaf,
        Yellow,
    }

    public static Kind Classify(byte r, byte g, byte b)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max == 0 || max == min)
        {
            return Kind.Other;
        }
        var value = max / 255.0;
        var saturation = (max - min) / (double)max;
        double hue = max == r ? 60.0 * (g - b) / (max - min)
            : max == g ? 60.0 * (2 + (b - r) / (double)(max - min))
            : 60.0 * (4 + (r - g) / (double)(max - min));
        if (hue < 0)
        {
            hue += 360;
        }
        if (hue is >= GreenHueLow and <= GreenHueHigh && saturation >= GreenSaturation && value >= GreenValue)
        {
            return Kind.Leaf;
        }
        if (hue is >= YellowHueLow and < GreenHueLow && saturation >= YellowSaturation && value >= YellowValue)
        {
            return Kind.Yellow;
        }
        return Kind.Other;
    }

    /// <summary>
    /// Measures one area. The area is given in pixels of the full photo, which is <paramref name="fullWidth"/>
    /// wide; the image may be a reduced copy of it.
    /// </summary>
    public static PlantMeasure Measure(RasterImage image, BoxArea area, int fullWidth)
    {
        var scale = (double)image.Width / Math.Max(1, fullWidth);
        var left = Math.Clamp((int)Math.Floor(area.X * scale), 0, image.Width);
        var top = Math.Clamp((int)Math.Floor(area.Y * scale), 0, image.Height);
        var right = Math.Clamp((int)Math.Ceiling((area.X + area.Width) * scale), left, image.Width);
        var bottom = Math.Clamp((int)Math.Ceiling((area.Y + area.Height) * scale), top, image.Height);

        int leaf = 0, yellow = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var i = 4 * (y * image.Width + x);
                switch (Classify(image.Rgba[i], image.Rgba[i + 1], image.Rgba[i + 2]))
                {
                    case Kind.Leaf: leaf++; break;
                    case Kind.Yellow: yellow++; break;
                }
            }
        }
        var pixels = (right - left) * (bottom - top);
        var plant = leaf + yellow;
        return new PlantMeasure(
            pixels == 0 ? 0 : (double)plant / pixels,
            plant == 0 ? 0 : (double)yellow / plant,
            pixels, plant);
    }

    /// <summary>
    /// Decodes a photo reduced to about <see cref="MeasureSize"/> on its longer side, using the JPEG
    /// decoder's own scaling. Returns the image and the full photo's width.
    /// </summary>
    public static (RasterImage Image, int FullWidth) LoadForMeasuring(string path)
    {
        using var data = SKData.CreateCopy(File.ReadAllBytes(path));
        using var codec = SKCodec.Create(data) ?? throw new GrowCamException($"cannot read {Path.GetFileName(path)} as an image");
        var full = codec.Info.Size;
        var size = full;
        foreach (var scale in new[] { 0.125f, 0.25f, 0.5f })
        {
            var candidate = codec.GetScaledDimensions(scale);
            if (Math.Max(candidate.Width, candidate.Height) >= MeasureSize)
            {
                size = candidate;
                break;
            }
        }
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            throw new GrowCamException($"cannot read {Path.GetFileName(path)} as an image");
        }
        return (new RasterImage(info.Width, info.Height, bitmap.GetPixelSpan().ToArray()), full.Width);
    }
}
