using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using GrowCam.App.ViewModels;
using GrowCam.Core.Data;

namespace GrowCam.App.Views;

/// <summary>
/// A photo that fits its space, zooms with the mouse wheel, pans by dragging and toggles between
/// "fit" and 100 % on a double click. It shows the reduced copy and loads the full photo only
/// when zoomed past what the copy can show. It also shows the photo's boxes. When
/// <see cref="CanEdit"/> is set, a right-drag or Shift-drag draws one and a right-click on a box
/// asks for it to be removed; with Ctrl held the drawn box is for old damage. In area mode the
/// plant areas are shown, and the same gestures draw and remove those instead.
/// </summary>
public sealed class ZoomableImage : Border
{
    public static readonly DependencyProperty PhotoProperty = DependencyProperty.Register(
        nameof(Photo), typeof(PhotoItem), typeof(ZoomableImage),
        new PropertyMetadata(null, (target, _) => ((ZoomableImage)target).Show()));

    public static readonly DependencyProperty BoxesProperty = DependencyProperty.Register(
        nameof(Boxes), typeof(IReadOnlyList<PhotoBox>), typeof(ZoomableImage),
        new PropertyMetadata(null, (target, _) => ((ZoomableImage)target).PlaceBoxes()));

    public static readonly DependencyProperty AreasProperty = DependencyProperty.Register(
        nameof(Areas), typeof(IReadOnlyList<PlantArea>), typeof(ZoomableImage),
        new PropertyMetadata(null, (target, _) => ((ZoomableImage)target).PlaceBoxes()));

    public static readonly DependencyProperty AreaModeProperty = DependencyProperty.Register(
        nameof(AreaMode), typeof(bool), typeof(ZoomableImage),
        new PropertyMetadata(false, (target, _) => ((ZoomableImage)target).PlaceBoxes()));

    private const double SmallestDrag = 6; // view units; anything shorter is a click

    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private Point? _boxStart;
    private Point _boxEnd;
    private bool _boxForOldDamage;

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
        _canvas.Children.Add(_overlay);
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
        _canvas.MouseLeftButtonUp += OnUp;
        _canvas.MouseRightButtonDown += OnRightDown;
        _canvas.MouseRightButtonUp += OnUp;
        _canvas.LostMouseCapture += (_, _) =>
        {
            _drag = null;
            if (_boxStart is not null)
            {
                _boxStart = null;
                PlaceBoxes();
            }
        };
    }

    public IReadOnlyList<PhotoBox>? Boxes
    {
        get => (IReadOnlyList<PhotoBox>?)GetValue(BoxesProperty);
        set => SetValue(BoxesProperty, value);
    }

    public IReadOnlyList<PlantArea>? Areas
    {
        get => (IReadOnlyList<PlantArea>?)GetValue(AreasProperty);
        set => SetValue(AreasProperty, value);
    }

    /// <summary>Whether the plant areas are shown and edited instead of the boxes.</summary>
    public bool AreaMode
    {
        get => (bool)GetValue(AreaModeProperty);
        set => SetValue(AreaModeProperty, value);
    }

    /// <summary>A plant area was drawn, in pixels of the full photo.</summary>
    public event Action<BoxArea>? AreaDrawn;

    /// <summary>A plant area was right-clicked.</summary>
    public event Action<PlantArea>? AreaClicked;

    /// <summary>Whether boxes can be drawn and removed here.</summary>
    public bool CanEdit { get; set; }

    /// <summary>A box was drawn, in pixels of the full photo; the flag says it marks old damage.</summary>
    public event Action<BoxArea, bool>? BoxDrawn;

    /// <summary>A box was right-clicked.</summary>
    public event Action<PhotoBox>? BoxClicked;

    /// <summary>The rectangles on screen, the one being drawn last.</summary>
    internal IReadOnlyList<Rectangle> Outlines => [.. _overlay.Children.OfType<Rectangle>()];

    /// <summary>Starts a box at a point of the view.</summary>
    internal bool BeginBox(Point at, bool oldDamage)
    {
        if (!CanEdit || _image.Source is null)
        {
            return false;
        }
        _boxStart = _boxEnd = at;
        _boxForOldDamage = oldDamage;
        return true;
    }

    internal void DragBox(Point at)
    {
        if (_boxStart is not null)
        {
            _boxEnd = at;
            PlaceBoxes();
        }
    }

    /// <summary>Finishes the box. A drag draws one; a click removes the box under it.</summary>
    internal void EndBox()
    {
        if (_boxStart is not { } start)
        {
            return;
        }
        _boxStart = null;
        if (Math.Abs(_boxEnd.X - start.X) < SmallestDrag || Math.Abs(_boxEnd.Y - start.Y) < SmallestDrag)
        {
            PlaceBoxes();
            var (x, y) = ToPhoto(start);
            if (AreaMode)
            {
                var area = Areas?
                    .Where(a => x >= a.Area.X && x <= a.Area.X + a.Area.Width
                                && y >= a.Area.Y && y <= a.Area.Y + a.Area.Height)
                    .MinBy(a => (long)a.Area.Width * a.Area.Height);
                if (area is not null)
                {
                    AreaClicked?.Invoke(area);
                }
                return;
            }
            // The smallest one, so that a box inside another can still be reached.
            var hit = Boxes?
                .Where(b => x >= b.Area.X && x <= b.Area.X + b.Area.Width
                            && y >= b.Area.Y && y <= b.Area.Y + b.Area.Height)
                .MinBy(b => (long)b.Area.Width * b.Area.Height);
            if (hit is not null)
            {
                BoxClicked?.Invoke(hit);
            }
            return;
        }
        var (x1, y1) = ToPhoto(start);
        var (x2, y2) = ToPhoto(_boxEnd);
        var left = (int)Math.Floor(Math.Clamp(Math.Min(x1, x2), 0, _zoom.ImageWidth));
        var top = (int)Math.Floor(Math.Clamp(Math.Min(y1, y2), 0, _zoom.ImageHeight));
        var right = (int)Math.Ceiling(Math.Clamp(Math.Max(x1, x2), 0, _zoom.ImageWidth));
        var bottom = (int)Math.Ceiling(Math.Clamp(Math.Max(y1, y2), 0, _zoom.ImageHeight));
        PlaceBoxes();
        if (right > left && bottom > top && AreaMode)
        {
            AreaDrawn?.Invoke(new BoxArea(left, top, right - left, bottom - top));
        }
        else if (right > left && bottom > top)
        {
            BoxDrawn?.Invoke(new BoxArea(left, top, right - left, bottom - top), _boxForOldDamage);
        }
    }

    private (double X, double Y) ToPhoto(Point at) =>
        ((at.X - _zoom.OffsetX) / _zoom.Scale, (at.Y - _zoom.OffsetY) / _zoom.Scale);

    // Boxes are placed in view units, so that their outline stays as thick at any zoom.
    private void PlaceBoxes()
    {
        _overlay.Children.Clear();
        if (_image.Source is null)
        {
            return;
        }
        if (AreaMode)
        {
            foreach (var area in Areas ?? [])
            {
                var (x, y) = (_zoom.OffsetX + area.Area.X * _zoom.Scale, _zoom.OffsetY + area.Area.Y * _zoom.Scale);
                AddOutline(x, y, area.Area.Width * _zoom.Scale, area.Area.Height * _zoom.Scale, AreaBrush, null, 3);
                var name = new TextBlock
                {
                    Text = area.Name,
                    Foreground = Brushes.Black,
                    Background = AreaBrush,
                    Padding = new Thickness(4, 1, 4, 1),
                    FontWeight = FontWeights.SemiBold,
                };
                Canvas.SetLeft(name, x);
                Canvas.SetTop(name, y);
                _overlay.Children.Add(name);
            }
        }
        else
        {
            foreach (var box in Boxes ?? [])
            {
                AddOutline(_zoom.OffsetX + box.Area.X * _zoom.Scale, _zoom.OffsetY + box.Area.Y * _zoom.Scale,
                    box.Area.Width * _zoom.Scale, box.Area.Height * _zoom.Scale, box.Kind == BoxKind.OldDamage);
            }
        }
        if (_boxStart is { } start)
        {
            var (x, y, width, height) = (Math.Min(start.X, _boxEnd.X), Math.Min(start.Y, _boxEnd.Y),
                Math.Abs(_boxEnd.X - start.X), Math.Abs(_boxEnd.Y - start.Y));
            if (AreaMode)
            {
                AddOutline(x, y, width, height, AreaBrush, null, 3);
            }
            else
            {
                AddOutline(x, y, width, height, _boxForOldDamage);
            }
        }
    }

    private Brush AreaBrush => TryFindResource("Area") as Brush ?? Brushes.DeepSkyBlue;

    private void AddOutline(double x, double y, double width, double height, bool oldDamage) =>
        AddOutline(x, y, width, height,
            TryFindResource(oldDamage ? "Unsure" : "Stressed") as Brush ?? (oldDamage ? Brushes.Gold : Brushes.Red),
            oldDamage ? [4, 2] : null, 2);

    private void AddOutline(double x, double y, double width, double height, Brush stroke, DoubleCollection? dashes,
        double thickness)
    {
        var outline = new Rectangle
        {
            Width = width,
            Height = height,
            StrokeThickness = thickness,
            Stroke = stroke,
            StrokeDashArray = dashes,
        };
        Canvas.SetLeft(outline, x);
        Canvas.SetTop(outline, y);
        _overlay.Children.Add(outline);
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
        _boxStart = null;
        Framing = null;
        PlaceBoxes();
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
        PlaceBoxes();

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
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            StartBox(at);
            return;
        }
        if (e.ClickCount == 2)
        {
            _zoom.Toggle(at.X, at.Y);
            Changed();
            return;
        }
        _drag = at;
        _canvas.CaptureMouse();
    }

    private void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        StartBox(e.GetPosition(_canvas));
        e.Handled = true;
    }

    private void StartBox(Point at)
    {
        if (_drag is null && BeginBox(at, (Keyboard.Modifiers & ModifierKeys.Control) != 0))
        {
            _canvas.CaptureMouse();
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        EndBox(); // before the capture is let go, which would drop the box
        _canvas.ReleaseMouseCapture();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_boxStart is not null)
        {
            DragBox(e.GetPosition(_canvas));
            return;
        }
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
