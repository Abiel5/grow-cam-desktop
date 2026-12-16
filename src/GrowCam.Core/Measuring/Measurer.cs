using GrowCam.Core.Data;
using GrowCam.Core.Imaging;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Measuring;

public sealed record MeasureResult(int Photos, int Values, IReadOnlyList<string> Problems)
{
    public string Summary => Photos == 0 && Problems.Count == 0
        ? "nothing new to measure"
        : $"measured {Photos} photo{(Photos == 1 ? "" : "s")}" + (Problems.Count > 0 ? $", {Problems.Count} could not be read" : "");
}

/// <summary>
/// Measures the plant areas of the photos. Photos that are dark, marked bad or have no plant areas are
/// left out. A photo is read only when one of its areas has not been measured with the current method.
/// </summary>
public static class Measurer
{
    private sealed record Work(string PhotoId, string File, IReadOnlyList<PlantArea> Areas);

    public static MeasureResult Run(DataFolder folder, bool again = false, Action<int, int>? progress = null,
        CancellationToken cancel = default)
    {
        var work = Plan(folder, again);
        var files = new PhotoFiles(folder);
        var problems = new List<string>();
        int photos = 0, values = 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        for (var i = 0; i < work.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Invoke(i, work.Count);
            var item = work[i];
            List<Measurement> found;
            try
            {
                var (image, fullWidth) = PlantColors.LoadForMeasuring(files.Original(item.File));
                found = [.. item.Areas.Select(area =>
                {
                    var measure = PlantColors.Measure(image, area.Area, fullWidth);
                    return new Measurement(item.PhotoId, area.Id, measure.Canopy, measure.Yellow, PlantColors.Method, now);
                })];
            }
            catch (Exception error) when (error is GrowCamException or IOException or UnauthorizedAccessException)
            {
                problems.Add($"{item.PhotoId}: {error.Message}");
                continue;
            }

            // Short-lived, so that the labeling screen is never kept waiting.
            using var dataset = Dataset.Open(folder);
            using var transaction = dataset.Connection.BeginTransaction();
            foreach (var value in found)
            {
                dataset.Measurements.Save(value);
            }
            transaction.Commit();
            photos++;
            values += found.Count;
        }
        progress?.Invoke(work.Count, work.Count);
        return new MeasureResult(photos, values, problems);
    }

    /// <summary>How many photos a run would read.</summary>
    public static int Pending(DataFolder folder) => Plan(folder, again: false).Count;

    private static List<Work> Plan(DataFolder folder, bool again)
    {
        using var dataset = Dataset.Open(folder);
        var work = new List<Work>();
        foreach (var photo in dataset.Photos.Taken())
        {
            if (photo.File is null || photo.LightSeen == 0 || photo.Usable == LabelText.Bad)
            {
                continue;
            }
            var areas = dataset.Areas.InEffect(photo.TentId, photo.Ts)
                .Where(area => again || !dataset.Measurements.Has(photo.PhotoId, area.Id, PlantColors.Method))
                .ToList();
            if (areas.Count > 0)
            {
                work.Add(new Work(photo.PhotoId, photo.File, areas));
            }
        }
        return work;
    }
}
