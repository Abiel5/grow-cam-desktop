using System.Globalization;
using GrowCam.Core.Data;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Measuring;

/// <summary>One measured photo of a plant, with what stands out about it.</summary>
public sealed record TrendPoint(string PhotoId, double Ts, string LightDay, double Canopy, double Yellow,
    IReadOnlyList<string> Flags)
{
    public bool IsFlagged => Flags.Count > 0;
}

/// <summary>One plant area's measurements. Until is when the next set of areas takes over, if one does.</summary>
public sealed record PlantSeries(PlantArea Area, double? Until, IReadOnlyList<TrendPoint> Points);

/// <summary>The middle values of one light day, for a chart.</summary>
public sealed record DailyValue(string LightDay, double Canopy, double Yellow, bool Flagged);

/// <summary>A plant's numbers for one photo, as the label panel shows them.</summary>
public sealed record PlantReading(string Name, TrendPoint? Point);

/// <summary>
/// The rules that flag a photo. A plant is compared only with itself, and only with photos taken at
/// about the same time of day on earlier light days, because leaves sit differently through the day.
/// </summary>
public static class Trends
{
    /// <summary>Photos this close in time of day count as the same slot.</summary>
    public const double SlotMinutes = 60;

    /// <summary>Canopy this much below the middle of the last few days is flagged as shrinking.</summary>
    public const double ShrinkShare = 0.10;
    public const int ShrinkDays = 3;

    /// <summary>Canopy no more than this much above its value this many days earlier is flagged as not growing.</summary>
    public const double StallGrowth = 0.02;
    public const int StallDays = 3;

    /// <summary>Past this canopy the area is mostly leaf, and a stall says little.</summary>
    public const double StallCanopyLimit = 0.60;

    /// <summary>Yellow at least this many points above, and twice, the middle of the last few days is flagged.</summary>
    public const double YellowRise = 0.02;
    public const int YellowDays = 5;

    /// <summary>The fewest earlier photos a comparison needs.</summary>
    public const int Fewest = 2;

    public static IReadOnlyList<TrendPoint> Analyze(IReadOnlyList<MeasuredPhoto> rows, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var ordered = rows.OrderBy(row => row.Ts).ToList();
        var points = new List<TrendPoint>(ordered.Count);
        foreach (var row in ordered)
        {
            var day = ParseDay(row.LightDay);
            var slot = MinuteOfDay(row.Ts, zone);
            // The same slot on earlier light days, newest first.
            var earlier = ordered
                .Where(other => string.CompareOrdinal(other.LightDay, row.LightDay) < 0
                                && SameSlot(slot, MinuteOfDay(other.Ts, zone)))
                .OrderByDescending(other => other.Ts)
                .ToList();
            points.Add(new TrendPoint(row.Value.PhotoId, row.Ts, row.LightDay, row.Value.Canopy, row.Value.Yellow,
                Flags(row, day, earlier)));
        }
        return points;
    }

    private static List<string> Flags(MeasuredPhoto row, DateOnly day, List<MeasuredPhoto> earlier)
    {
        var flags = new List<string>();
        var canopy = row.Value.Canopy;

        var recent = earlier.Take(ShrinkDays).Select(e => e.Value.Canopy).ToList();
        var shrinking = false;
        if (recent.Count >= Fewest)
        {
            var middle = Median(recent);
            if (middle >= 0.01 && canopy < middle * (1 - ShrinkShare))
            {
                shrinking = true;
                flags.Add(Text($"canopy {(1 - canopy / middle) * 100:0}% smaller than its last {recent.Count} days"));
            }
        }

        if (!shrinking && canopy < StallCanopyLimit)
        {
            var before = earlier.FirstOrDefault(e => ParseDay(e.LightDay).DayNumber <= day.DayNumber - StallDays);
            if (before is not null && before.Value.Canopy >= 0.01 && canopy <= before.Value.Canopy * (1 + StallGrowth))
            {
                var days = day.DayNumber - ParseDay(before.LightDay).DayNumber;
                flags.Add(Text($"no growth in {days} days"));
            }
        }

        var yellows = earlier.Take(YellowDays).Select(e => e.Value.Yellow).ToList();
        if (yellows.Count >= Fewest)
        {
            var middle = Median(yellows);
            var yellow = row.Value.Yellow;
            if (yellow >= middle + YellowRise && yellow >= 2 * middle)
            {
                flags.Add(Text($"yellowing up to {yellow * 100:0.0}% from about {middle * 100:0.0}%"));
            }
        }
        return flags;
    }

    /// <summary>The median of each light day, flagged when any of its photos is.</summary>
    public static IReadOnlyList<DailyValue> Daily(IReadOnlyList<TrendPoint> points) =>
    [
        .. points.GroupBy(p => p.LightDay)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new DailyValue(g.Key, Median([.. g.Select(p => p.Canopy)]),
                Median([.. g.Select(p => p.Yellow)]), g.Any(p => p.IsFlagged))),
    ];

    /// <summary>Every plant area with its analyzed measurements.</summary>
    public static IReadOnlyList<PlantSeries> Series(DataFolder folder, TimeZoneInfo? zone = null)
    {
        using var dataset = Dataset.Open(folder);
        return
        [
            .. dataset.Areas.All().Select(area => new PlantSeries(area,
                dataset.Areas.NextSetAfter(area.TentId, area.FromTs),
                Analyze(dataset.Measurements.ForArea(area.Id), zone))),
        ];
    }

    /// <summary>The plants of one photo, with their numbers if they have been measured.</summary>
    public static IReadOnlyList<PlantReading> ForPhoto(DataFolder folder, string photoId, TimeZoneInfo? zone = null)
    {
        using var dataset = Dataset.Open(folder);
        var photo = dataset.Photos.Find(photoId);
        if (photo is null)
        {
            return [];
        }
        return
        [
            .. dataset.Areas.InEffect(photo.TentId, photo.Ts).Select(area => new PlantReading(area.Name,
                Analyze(dataset.Measurements.ForArea(area.Id), zone).FirstOrDefault(p => p.PhotoId == photoId))),
        ];
    }

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }
        var sorted = values.Order().ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    private static bool SameSlot(double a, double b)
    {
        var gap = Math.Abs(a - b);
        return Math.Min(gap, 1440 - gap) <= SlotMinutes;
    }

    private static double MinuteOfDay(double ts, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000)), zone);
        return local.TimeOfDay.TotalMinutes;
    }

    private static DateOnly ParseDay(string day) =>
        DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
