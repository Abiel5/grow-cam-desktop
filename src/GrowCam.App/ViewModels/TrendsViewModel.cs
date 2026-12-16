using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using GrowCam.Core.Measuring;
using GrowCam.Core.Settings;

namespace GrowCam.App.ViewModels;

/// <summary>A flagged photo in the trends panel.</summary>
public sealed record FlagItem(string PhotoId, string When, string Text);

/// <summary>One plant area's charts and flags.</summary>
public sealed record PlantChart(string Title, string Latest, IReadOnlyList<DailyValue> Days, IReadOnlyList<FlagItem> Flags);

/// <summary>A plant's numbers for the photo on screen.</summary>
public sealed record PlantLine(string Text, string Flags)
{
    public bool IsFlagged => Flags.Length > 0;
}

/// <summary>The trends panel, and the measuring that runs behind it.</summary>
public sealed partial class TrendsViewModel : ObservableObject
{
    private readonly Func<DataFolder?> _folder;
    private Task? _measuring;
    private bool _again;

    [ObservableProperty]
    private IReadOnlyList<PlantChart> _plants = [];

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isMeasuring;

    public TrendsViewModel(Func<DataFolder?> folder) => _folder = folder;

    /// <summary>Raised on the view-models' thread after measuring finished.</summary>
    public event Action? Measured;

    public async Task LoadAsync()
    {
        if (_folder() is not { } folder)
        {
            return;
        }
        IsLoading = true;
        try
        {
            var series = await Task.Run(() => Trends.Series(folder));
            Plants = [.. series.OrderByDescending(s => s.Area.FromTs).ThenBy(s => s.Area.Id).Select(Chart)];
            Message = Plants.Count == 0
                ? "No plant areas yet. Open a photo, press P and drag a box around each plant."
                : "Daily middle values. Red dots are days with a flagged photo; click a flag to open its photo.";
        }
        catch (Exception error)
        {
            Message = error.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Measures whatever is missing. A call while measuring runs once more afterwards.</summary>
    public async Task MeasureAsync()
    {
        if (_measuring is not null)
        {
            _again = true;
            await _measuring;
            return;
        }
        if (_folder() is not { } folder)
        {
            return;
        }
        IsMeasuring = true;
        try
        {
            do
            {
                _again = false;
                _measuring = Task.Run(() => Measurer.Run(folder));
                var result = await (Task<MeasureResult>)_measuring;
                Message = $"Plants: {result.Summary}.";
            }
            while (_again);
        }
        catch (Exception error)
        {
            Message = error.Message;
        }
        finally
        {
            _measuring = null;
        }
        Measured?.Invoke(); // before IsMeasuring drops, so that whoever waits on it sees the results
        IsMeasuring = false;
    }

    private static PlantChart Chart(PlantSeries series)
    {
        var title = $"{series.Area.Name} · tent {series.Area.TentId} · areas from {Day(series.Area.FromTs)}"
                    + (series.Until is { } until ? $" to {Day(until)}" : "");
        var last = series.Points.LastOrDefault();
        var latest = last is null ? "not measured yet"
            : string.Create(CultureInfo.InvariantCulture,
                $"latest: canopy {last.Canopy * 100:0.0}% · yellow {last.Yellow * 100:0.0}%");
        var flags = series.Points.Where(p => p.IsFlagged).OrderByDescending(p => p.Ts)
            .Select(p => new FlagItem(p.PhotoId, PhotoItem.Format(p.Ts), string.Join("; ", p.Flags)))
            .ToList();
        return new PlantChart(title, latest, Trends.Daily(series.Points), flags);
    }

    private static string Day(double ts) => DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000))
        .ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture);

    /// <summary>The words for a plant's numbers on one photo.</summary>
    public static PlantLine Line(PlantReading reading) => reading.Point is not { } point
        ? new PlantLine($"{reading.Name}: not measured yet", "")
        : new PlantLine(string.Create(CultureInfo.InvariantCulture,
                $"{reading.Name}: canopy {point.Canopy * 100:0.0}% · yellow {point.Yellow * 100:0.0}%"),
            string.Join("; ", point.Flags));
}
