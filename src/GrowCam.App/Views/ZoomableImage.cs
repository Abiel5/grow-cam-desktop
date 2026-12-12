using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GrowCam.App.ViewModels;

namespace GrowCam.App.Views;

/// <summary>
/// A photo that fits its space, zooms with the mouse wheel, pans by dragging and toggles between
/// "fit" and 100 % on a double click. It shows the reduced copy and loads the full photo only
/// when zoomed past what the copy can show.
/// </summary>
public sealed class ZoomableImage : Border
{
    public static readonly DependencyProperty PhotoProperty = DependencyProperty.Register(
        nameof(Photo), typeof(PhotoItem), typeof(ZoomableImage),
        new PropertyMetadata(null, (target, _) => ((ZoomableImage)target).Show()));

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Black };
    private readonly ZoomState _zoom = new();
    private readonly MatrixTransform _transform = new();
    private bool _fullRequested;
    private Point? _drag;

    public ZoomableImage()
    {
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _image.RenderTransform = _transform;
        _canvas.Children.Add(_image);
        Child = _canvas;
        _canvas.SizeChanged += (_, e) =>
        {
            _zoom.PixelsPerUnit = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _zoom.SetView(e.NewSize.Width, e.NewSize.Height);
            Apply();
        };
        _canvas.MouseWheel += OnWheel;
        _canvas.MouseLeftButtonDown += OnDown;
        _canvas.MouseMove += OnMove;
        _canvas.MouseLeftButtonUp += (_, _) => _canvas.ReleaseMouseCapture();
        _canvas.LostMouseCapture += (_, _) => _drag = null;
    }

    public PhotoItem? Photo
    {
        get => (PhotoItem?)GetValue(PhotoProperty);
        set => SetValue(PhotoProperty, value);
    }

    /// <summary>Raised when the user zooms or pans.</summary>
    public event EventHandler? ViewChanged;

    public (double Zoom, double CenterX, double CenterY)? Framing { get; private set; }

    /// <summary>Shows the same part of the scene as another view.</summary>
    public void Follow((double Zoom, double CenterX, double CenterY) framing)
    {
        Framing = framing;
        _zoom.Apply(framing);
        Apply();
    }

    /// <summary>Zooms about a point of the view, as the mouse wheel does.</summary>
    internal void ZoomBy(double factor, Point at)
    {
        _zoom.ZoomBy(factor, at.X, at.Y);
        Changed();
    }

    /// <summary>The bitmap on screen: the reduced copy, or the full photo once zoomed in.</summary>
    internal System.Windows.Media.Imaging.BitmapSource? Bitmap => _image.Source as System.Windows.Media.Imaging.BitmapSource;

    private async void Show()
    {
        var photo = Photo;
        _image.Source = null;
        _fullRequested = false;
        Framing = null;
        if (photo is null)
        {
            return;
        }
        var loaded = await PhotoImages.LoadAsync(photo.Large);
        if (Photo != photo || loaded is null)
        {
            return;
        }
        _image.Width = loaded.FullWidth;
        _image.Height = loaded.FullHeight;
        _image.Source = loaded.Bitmap;
        _zoom.SetImage(loaded.FullWidth, loaded.FullHeight);
        if (Framing is { } framing)
        {
            _zoom.Apply(framing);
        }
        Apply();
    }

    private async void Apply()
    {
        _transform.Matrix = new Matrix(_zoom.Scale, 0, 0, _zoom.Scale, _zoom.OffsetX, _zoom.OffsetY);
        _canvas.Cursor = _zoom.IsFit ? Cursors.Arrow : Cursors.SizeAll;

        var shown = _zoom.ImageWidth * _zoom.Scale * _zoom.PixelsPerUnit;
        if (_fullRequested || _zoom.IsFit || Photo is not { } photo
            || _image.Source is not System.Windows.Media.Imaging.BitmapSource copy || shown <= copy.PixelWidth * 1.05)
        {
            return;
        }
        _fullRequested = true;
        var full = await PhotoImages.LoadAsync(photo.Full);
        if (Photo == photo && full is not null)
        {
            _image.Source = full.Bitmap;
        }
    }

    private void Changed()
    {
        Apply();
        Framing = _zoom.Framing;
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        ZoomBy(Math.Pow(1.25, e.Delta / 120.0), e.GetPosition(_canvas));
        e.Handled = true;
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        var at = e.GetPosition(_canvas);
        if (e.ClickCount == 2)
        {
            _zoom.Toggle(at.X, at.Y);
            Changed();
            return;
        }
        _drag = at;
        _canvas.CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_drag is not { } last)
        {
            return;
        }
        var at = e.GetPosition(_canvas);
        _zoom.Pan(at.X - last.X, at.Y - last.Y);
        _drag = at;
        Changed();
    }
}
