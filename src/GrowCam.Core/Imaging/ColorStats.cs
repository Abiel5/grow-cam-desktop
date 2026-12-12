namespace GrowCam.Core.Imaging;

/// <summary>Mean luminance, and the red and blue share of the total.</summary>
public sealed record ColorMeasure(double Luma, double Red, double Blue);

/// <summary>The mean and the spread (max minus min) of each value across photos.</summary>
public sealed record ColorSummary(ColorMeasure Mean, ColorMeasure Spread);

/// <summary>Shows whether color and brightness stay steady over a set of photos.</summary>
public static class ColorStats
{
    public static ColorMeasure Measure(RasterImage image, Crop? crop = null)
    {
        var (left, top, right, bottom) = (crop ?? Crop.Full).Pixels(image.Width, image.Height);
        long r = 0, g = 0, b = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var i = 4 * (y * image.Width + x);
                r += image.Rgba[i];
                g += image.Rgba[i + 1];
                b += image.Rgba[i + 2];
            }
        }
        double count = Math.Max(1, (long)(right - left) * (bottom - top));
        double red = r / count, green = g / count, blue = b / count;
        var total = red + green + blue;
        if (total == 0)
        {
            total = 1;
        }
        return new ColorMeasure(0.299 * red + 0.587 * green + 0.114 * blue, red / total, blue / total);
    }

    public static ColorSummary Summarize(IReadOnlyList<ColorMeasure> rows)
    {
        double Spread(Func<ColorMeasure, double> value) => rows.Max(value) - rows.Min(value);
        return new ColorSummary(
            new ColorMeasure(rows.Average(m => m.Luma), rows.Average(m => m.Red), rows.Average(m => m.Blue)),
            new ColorMeasure(Spread(m => m.Luma), Spread(m => m.Red), Spread(m => m.Blue)));
    }
}
