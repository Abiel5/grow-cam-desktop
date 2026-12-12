using System.Globalization;
using SkiaSharp;

namespace GrowCam.Core.Imaging;

/// <summary>A decoded photo as 8-bit RGBA, exactly as stored: no color management, no rotation.</summary>
public sealed class RasterImage
{
    public RasterImage(int width, int height, byte[] rgba)
    {
        if (rgba.Length != width * height * 4)
        {
            throw new ArgumentException("expected four bytes per pixel", nameof(rgba));
        }
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }

    public static RasterImage Load(string path)
    {
        using var data = SKData.CreateCopy(File.ReadAllBytes(path));
        using var codec = SKCodec.Create(data) ?? throw NotAnImage(path);
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result != SKCodecResult.Success)
        {
            throw NotAnImage(path);
        }
        return new RasterImage(info.Width, info.Height, bitmap.GetPixelSpan().ToArray());
    }

    private static GrowCamException NotAnImage(string path) =>
        new($"cannot read {Path.GetFileName(path)} as an image");
}

/// <summary>A part of a photo, as fractions of its width and height.</summary>
public readonly record struct Crop(double Left, double Top, double Right, double Bottom)
{
    public static readonly Crop Full = new(0, 0, 1, 1);
    public static readonly Crop Middle = new(0.25, 0.25, 0.75, 0.75);

    public static Crop Parse(string text)
    {
        var parts = text.Split(',');
        var values = new double[4];
        var valid = parts.Length == 4;
        for (var i = 0; valid && i < 4; i++)
        {
            valid = double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]);
        }
        if (!valid || !(0 <= values[0] && values[0] < values[2] && values[2] <= 1
                        && 0 <= values[1] && values[1] < values[3] && values[3] <= 1))
        {
            throw new FormatException("crop must be x0,y0,x1,y1 as fractions, for example 0.25,0.25,0.75,0.75");
        }
        return new Crop(values[0], values[1], values[2], values[3]);
    }

    /// <summary>The pixel box, each edge rounded down.</summary>
    public (int Left, int Top, int Right, int Bottom) Pixels(int width, int height) =>
        ((int)(Left * width), (int)(Top * height), (int)(Right * width), (int)(Bottom * height));
}
