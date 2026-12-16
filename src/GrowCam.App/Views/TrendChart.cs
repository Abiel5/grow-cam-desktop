using System.Globalization;
using System.Windows;
using System.Windows.Media;
using GrowCam.Core.Measuring;

namespace GrowCam.App.Views;

/// <summary>
/// A small line chart of one plant's daily values: canopy, or with <see cref="ShowYellow"/> the
/// yellow share. Days with a flagged photo are drawn as red dots.
/// </summary>
public sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<DailyValue>), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowYellowProperty = DependencyProperty.Register(
        nameof(ShowYellow), typeof(bool), typeof(TrendChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Left = 44, Right = 8, Top = 8, Bottom = 18;

    public IReadOnlyList<DailyValue>? Values
    {
        get => (IReadOnlyList<DailyValue>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public bool ShowYellow
    {
        get => (bool)GetValue(ShowYellowProperty);
        set => SetValue(ShowYellowProperty, value);
    }

    /// <summary>The points as drawn, for tests.</summary>
    internal IReadOnlyList<Point> Points { get; private set; } = [];

    protected override void OnRender(DrawingContext context)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        var dim = TryFindResource("Dim") as Brush ?? Brushes.Gray;
        var line = TryFindResource(ShowYellow ? "Unsure" : "Healthy") as Brush ?? Brushes.LimeGreen;
        var flagged = TryFindResource("Stressed") as Brush ?? Brushes.Red;
        var grid = new Pen(TryFindResource("Line") as Brush ?? Brushes.DimGray, 1);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        var values = Values ?? [];
        var numbers = values.Select(v => ShowYellow ? v.Yellow : v.Canopy).ToList();
        var top = Math.Max(numbers.DefaultIfEmpty(0).Max() * 1.15, ShowYellow ? 0.02 : 0.05);
        var plotWidth = Math.Max(1, width - Left - Right);
        var plotHeight = Math.Max(1, height - Top - Bottom);

        context.DrawLine(grid, new Point(Left, Top), new Point(Left + plotWidth, Top));
        context.DrawLine(grid, new Point(Left, Top + plotHeight), new Point(Left + plotWidth, Top + plotHeight));
        Label(context, Percent(top), new Point(2, Top - 6), dim);
        Label(context, "0%", new Point(2, Top + plotHeight - 7), dim);

        if (values.Count == 0)
        {
            Label(context, "not measured yet", new Point(Left + 8, Top + plotHeight / 2 - 8), dim);
            Points = [];
            return;
        }

        var points = numbers.Select((n, i) => new Point(
            Left + (values.Count == 1 ? plotWidth / 2 : i * plotWidth / (values.Count - 1)),
            Top + plotHeight * (1 - n / top))).ToList();
        Points = points;
        var pen = new Pen(line, 2);
        for (var i = 1; i < points.Count; i++)
        {
            context.DrawLine(pen, points[i - 1], points[i]);
        }
        for (var i = 0; i < points.Count; i++)
        {
            var flag = values[i].Flagged;
            context.DrawEllipse(flag ? flagged : line, null, points[i], flag ? 4.5 : 2.5, flag ? 4.5 : 2.5);
        }
        Label(context, Short(values[0].LightDay), new Point(Left, Top + plotHeight + 2), dim);
        if (values.Count > 1)
        {
            var last = Short(values[^1].LightDay);
            Label(context, last, new Point(Left + plotWidth - 30, Top + plotHeight + 2), dim);
        }
    }

    private static string Percent(double value) =>
        (value * 100).ToString(value < 0.1 ? "0.0" : "0", CultureInfo.InvariantCulture) + "%";

    private static string Short(string day) => day.Length >= 10 ? day[5..] : day;

    private void Label(DrawingContext context, string text, Point at, Brush brush) => context.DrawText(
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11,
            brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), at);
}
