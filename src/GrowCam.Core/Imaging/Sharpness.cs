namespace GrowCam.Core.Imaging;

/// <summary>
/// Focus score: the variance of a Laplacian-filtered grayscale copy over a crop. Higher is
/// sharper. Only scores of the same scene, size and light can be compared.
/// </summary>
public static class Sharpness
{
    public static double Score(RasterImage image, Crop? crop = null)
    {
        var (left, top, right, bottom) = (crop ?? Crop.Middle).Pixels(image.Width, image.Height);
        // The whole photo is filtered before cropping: the outermost rows and columns are left
        // unfiltered, and that border must not count as detail inside an inner crop.
        var filtered = Laplacian(Grayscale(image), image.Width, image.Height);

        double sum = 0, squares = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                double value = filtered[y * image.Width + x];
                sum += value;
                squares += value * value;
            }
        }
        double count = (long)(right - left) * (bottom - top);
        return count == 0 ? 0 : (squares - sum * sum / count) / count;
    }

    // The integer form of ITU-R 601 luma, rounded as the Python tools round it.
    private static byte[] Grayscale(RasterImage image)
    {
        var rgba = image.Rgba;
        var gray = new byte[image.Width * image.Height];
        for (var i = 0; i < gray.Length; i++)
        {
            gray[i] = (byte)((rgba[4 * i] * 19595 + rgba[4 * i + 1] * 38470 + rgba[4 * i + 2] * 7471 + 0x8000) >> 16);
        }
        return gray;
    }

    // Kernel [0,1,0, 1,-4,1, 0,1,0] with offset 128; border pixels are copied unchanged.
    private static byte[] Laplacian(byte[] gray, int width, int height)
    {
        var result = (byte[])gray.Clone();
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * width + x;
                var value = gray[i - width] + gray[i + width] + gray[i - 1] + gray[i + 1] - 4 * gray[i] + 128;
                result[i] = (byte)Math.Clamp(value, 0, 255);
            }
        }
        return result;
    }
}
