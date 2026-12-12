using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using GrowCam.App.ViewModels;
using GrowCam.Core;

namespace GrowCam.App.Views;

/// <summary>A decoded picture and the pixel size of the full photo it stands for.</summary>
public sealed record LoadedImage(BitmapSource Bitmap, int FullWidth, int FullHeight);

/// <summary>
/// Loads pictures off the UI thread. Also the attached property
/// <c>PhotoImages.Request</c>, which fills an <see cref="Image"/> when its picture is ready.
/// </summary>
public static class PhotoImages
{
    private static readonly SemaphoreSlim Decoders = new(4);
    private static int _pending;

    /// <summary>Pictures still being loaded.</summary>
    public static int Pending => Volatile.Read(ref _pending);

    public static readonly DependencyProperty RequestProperty = DependencyProperty.RegisterAttached(
        "Request", typeof(ImageRequest), typeof(PhotoImages), new PropertyMetadata(null, OnRequestChanged));

    public static ImageRequest? GetRequest(DependencyObject target) => (ImageRequest?)target.GetValue(RequestProperty);

    public static void SetRequest(DependencyObject target, ImageRequest? value) => target.SetValue(RequestProperty, value);

    private static async void OnRequestChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var image = (Image)target;
        image.Source = null;
        if (e.NewValue is not ImageRequest request)
        {
            return;
        }
        var loaded = await LoadAsync(request);
        if (GetRequest(image) == request) // the list may have been scrolled meanwhile
        {
            image.Source = loaded?.Bitmap;
        }
    }

    /// <summary>Returns null when there is no picture to show.</summary>
    public static async Task<LoadedImage?> LoadAsync(ImageRequest request)
    {
        Interlocked.Increment(ref _pending);
        try
        {
            await Decoders.WaitAsync();
            try
            {
                return await Task.Run(() => Load(request));
            }
            finally
            {
                Decoders.Release();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _pending);
        }
    }

    private static LoadedImage? Load(ImageRequest request)
    {
        try
        {
            var original = request.Files.Original(request.File);
            var path = request.Size is { } size
                ? request.Files.Reduced(request.PhotoId, request.File, size)
                : original;

            var bitmap = new BitmapImage();
            using (var stream = File.OpenRead(path))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
            }
            bitmap.Freeze();

            using var full = File.OpenRead(original);
            var header = BitmapFrame.Create(full, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return new LoadedImage(bitmap, header.PixelWidth, header.PixelHeight);
        }
        catch (Exception error) when (error is GrowCamException or IOException or UnauthorizedAccessException
                                          or NotSupportedException or FileFormatException)
        {
            return null;
        }
    }
}
