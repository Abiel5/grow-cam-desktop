using GrowCam.Core.Settings;
using GrowCam.Core.Sync;
using SkiaSharp;

namespace GrowCam.Core.Imaging;

/// <summary>The cached sizes of a photo, by their longer side in pixels.</summary>
public enum ViewSize
{
    Thumb = 320,
    Large = 1600,
}

/// <summary>
/// Finds photo files inside the archive and keeps reduced copies of them in cache\thumbs, under
/// the same names the earlier Python tool used.
/// </summary>
public sealed class PhotoFiles
{
    private const int JpegQuality = 85;

    private readonly DataFolder _folder;

    public PhotoFiles(DataFolder folder) => _folder = folder;

    /// <summary>The full photo. Anything that resolves outside the archive is refused.</summary>
    public string Original(string? relativeFile)
    {
        if (!string.IsNullOrEmpty(relativeFile))
        {
            var archive = Path.GetFullPath(_folder.Archive) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(_folder.Archive, relativeFile));
            if (path.StartsWith(archive, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            {
                var target = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName;
                if (target is null || target.StartsWith(archive, StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }
            }
        }
        throw new GrowCamException("no photo file");
    }

    /// <summary>A reduced copy, made on first use.</summary>
    public string Reduced(string photoId, string? relativeFile, ViewSize size)
    {
        var source = Original(relativeFile);
        if (!RemoteNames.IsSafePathPart(photoId))
        {
            throw new GrowCamException("no photo file");
        }
        var name = $"{photoId}-{(size == ViewSize.Thumb ? "thumb" : "large")}.jpg";
        var cached = Path.Combine(_folder.Cache, "thumbs", name);
        if (File.Exists(cached))
        {
            return cached;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
        var part = $"{cached}.{Environment.CurrentManagedThreadId}.part";
        using (var output = File.Create(part))
        {
            WriteReduced(source, (int)size, output);
        }
        try
        {
            File.Move(part, cached, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException && File.Exists(cached))
        {
            File.Delete(part); // another load made it first and is reading it
        }
        return cached;
    }

    /// <summary>The size of a photo fitted into a square box. Small photos are not enlarged.</summary>
    public static (int Width, int Height) Fit(int width, int height, int box)
    {
        if (box >= width && box >= height)
        {
            return (width, height);
        }
        var aspect = (double)width / height;
        return aspect <= 1
            ? (Closest(box * aspect, n => Math.Abs(aspect - (double)n / box)), box)
            : (box, Closest(box / aspect, n => n == 0 ? 0 : Math.Abs(aspect - (double)box / n)));
    }

    private static int Closest(double number, Func<int, double> error)
    {
        var low = (int)Math.Floor(number);
        var high = (int)Math.Ceiling(number);
        return Math.Max(error(low) <= error(high) ? low : high, 1);
    }

    private static void WriteReduced(string source, int box, Stream output)
    {
        using var data = SKData.CreateCopy(File.ReadAllBytes(source));
        using var codec = SKCodec.Create(data) ?? throw new GrowCamException("no photo file");
        var (width, height) = Fit(codec.Info.Width, codec.Info.Height, box);

        // A JPEG can be decoded at a fraction of its size, which is much faster. Stay at least
        // twice as large as the result so that the resize still has detail to work with.
        var decode = codec.Info.Size;
        foreach (var scale in new[] { 0.125f, 0.25f, 0.5f })
        {
            var candidate = codec.GetScaledDimensions(scale);
            if (candidate.Width >= 2 * width && candidate.Height >= 2 * height)
            {
                decode = candidate;
                break;
            }
        }

        var info = new SKImageInfo(decode.Width, decode.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var full = new SKBitmap(info);
        if (codec.GetPixels(info, full.GetPixels()) != SKCodecResult.Success)
        {
            throw new GrowCamException("no photo file");
        }
        using var reduced = full.Resize(info.WithSize(width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var encoded = reduced.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        encoded.SaveTo(output);
    }
}
