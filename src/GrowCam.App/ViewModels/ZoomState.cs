namespace GrowCam.App.ViewModels;

/// <summary>
/// Where a photo sits in a viewport. Positions and sizes of the view are in device-independent
/// units, of the image in photo pixels, and <see cref="Scale"/> turns the second into the first.
/// </summary>
public sealed class ZoomState
{
    private const double MaxMagnification = 8; // device pixels per photo pixel

    public double ImageWidth { get; private set; }
    public double ImageHeight { get; private set; }
    public double ViewWidth { get; private set; }
    public double ViewHeight { get; private set; }

    /// <summary>Device pixels per device-independent unit, 1.5 at 150 % display scaling.</summary>
    public double PixelsPerUnit { get; set; } = 1;

    public double Scale { get; private set; } = 1;
    public double OffsetX { get; private set; }
    public double OffsetY { get; private set; }

    /// <summary>True while the photo follows the window, until the user zooms.</summary>
    public bool IsFit { get; private set; } = true;

    public double FitScale => ImageWidth > 0 && ImageHeight > 0 && ViewWidth > 0 && ViewHeight > 0
        ? Math.Min(ViewWidth / ImageWidth, ViewHeight / ImageHeight)
        : 1;

    /// <summary>One photo pixel on one screen pixel.</summary>
    public double ActualScale => 1 / PixelsPerUnit;

    private double MaxScale => Math.Max(MaxMagnification / PixelsPerUnit, FitScale);

    public void SetImage(double width, double height)
    {
        (ImageWidth, ImageHeight) = (width, height);
        Fit();
    }

    public void SetView(double width, double height)
    {
        (ViewWidth, ViewHeight) = (width, height);
        if (IsFit)
        {
            Fit();
        }
        else
        {
            Scale = Math.Clamp(Scale, FitScale, MaxScale);
            Clamp();
        }
    }

    public void Fit()
    {
        IsFit = true;
        Scale = FitScale;
        Clamp();
    }

    /// <summary>Zooms so that the photo point under (x, y) stays there.</summary>
    public void ZoomTo(double scale, double x, double y)
    {
        var next = Math.Clamp(scale, FitScale, MaxScale);
        OffsetX = x - (x - OffsetX) * next / Scale;
        OffsetY = y - (y - OffsetY) * next / Scale;
        Scale = next;
        IsFit = next <= FitScale * 1.000001;
        Clamp();
    }

    public void ZoomBy(double factor, double x, double y) => ZoomTo(Scale * factor, x, y);

    /// <summary>Double-click: from the whole photo to 100 % at that point, and back.</summary>
    public void Toggle(double x, double y)
    {
        if (IsFit)
        {
            ZoomTo(ActualScale, x, y);
        }
        else
        {
            Fit();
        }
    }

    public void Pan(double dx, double dy)
    {
        OffsetX += dx;
        OffsetY += dy;
        Clamp();
    }

    /// <summary>
    /// The view as a zoom relative to "fit" and the photo point in the middle, as fractions.
    /// Two photos given the same values show the same part of the scene.
    /// </summary>
    public (double Zoom, double CenterX, double CenterY) Framing => (
        Scale / FitScale,
        ImageWidth > 0 ? (ViewWidth / 2 - OffsetX) / (ImageWidth * Scale) : 0.5,
        ImageHeight > 0 ? (ViewHeight / 2 - OffsetY) / (ImageHeight * Scale) : 0.5);

    public void Apply((double Zoom, double CenterX, double CenterY) framing)
    {
        Scale = Math.Clamp(FitScale * framing.Zoom, FitScale, MaxScale);
        IsFit = framing.Zoom <= 1.000001;
        OffsetX = ViewWidth / 2 - framing.CenterX * ImageWidth * Scale;
        OffsetY = ViewHeight / 2 - framing.CenterY * ImageHeight * Scale;
        Clamp();
    }

    // A photo smaller than the view is centered; a larger one cannot leave a gap at an edge.
    private void Clamp()
    {
        OffsetX = Limit(OffsetX, ViewWidth, ImageWidth * Scale);
        OffsetY = Limit(OffsetY, ViewHeight, ImageHeight * Scale);
    }

    private static double Limit(double offset, double view, double content) =>
        content <= view ? (view - content) / 2 : Math.Clamp(offset, view - content, 0);
}
