using GrowCam.Core.Imaging;
using SkiaSharp;

namespace GrowCam.Tests;

/// <summary>Synthetic images.</summary>
public static class Pictures
{
    public static RasterImage Flat(int width, int height, byte r, byte g, byte b)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (r, g, b, 255);
        }
        return new RasterImage(width, height, pixels);
    }

    /// <summary>A detailed scene: random blocks of gray, 8 pixels square.</summary>
    public static RasterImage Blocks(int width, int height, int seed = 1)
    {
        var random = new Random(seed);
        var image = Flat(width, height, 0, 0, 0);
        for (var x = 0; x < width; x += 8)
        {
            for (var y = 0; y < height; y += 8)
            {
                var level = (byte)random.Next(256);
                Paint(image, x, y, 8, 8, level, level, level);
            }
        }
        return image;
    }

    public static void Paint(RasterImage image, int left, int top, int width, int height, byte r, byte g, byte b)
    {
        for (var y = top; y < Math.Min(top + height, image.Height); y++)
        {
            for (var x = left; x < Math.Min(left + width, image.Width); x++)
            {
                var i = 4 * (y * image.Width + x);
                (image.Rgba[i], image.Rgba[i + 1], image.Rgba[i + 2]) = (r, g, b);
            }
        }
    }

    public static void Paste(RasterImage target, RasterImage source)
    {
        for (var y = 0; y < Math.Min(source.Height, target.Height); y++)
        {
            Array.Copy(source.Rgba, 4 * y * source.Width, target.Rgba, 4 * y * target.Width,
                4 * Math.Min(source.Width, target.Width));
        }
    }

    /// <summary>A box blur, good enough to make a scene soft.</summary>
    public static RasterImage Blur(RasterImage image, int radius)
    {
        var result = new RasterImage(image.Width, image.Height, (byte[])image.Rgba.Clone());
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                for (var channel = 0; channel < 3; channel++)
                {
                    int sum = 0, count = 0;
                    for (var dy = Math.Max(0, y - radius); dy <= Math.Min(image.Height - 1, y + radius); dy++)
                    {
                        for (var dx = Math.Max(0, x - radius); dx <= Math.Min(image.Width - 1, x + radius); dx++)
                        {
                            sum += image.Rgba[4 * (dy * image.Width + dx) + channel];
                            count++;
                        }
                    }
                    result.Rgba[4 * (y * image.Width + x) + channel] = (byte)(sum / count);
                }
            }
        }
        return result;
    }

    public static byte[] Encode(RasterImage image, SKEncodedImageFormat format = SKEncodedImageFormat.Png,
        int quality = 95)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        System.Runtime.InteropServices.Marshal.Copy(image.Rgba, 0, bitmap.GetPixels(), image.Rgba.Length);
        using var data = bitmap.Encode(format, quality);
        return data.ToArray();
    }

    public static byte[] Jpeg(int width = 640, int height = 480, byte level = 120) =>
        Encode(Flat(width, height, level, level, level), SKEncodedImageFormat.Jpeg, 90);
}
