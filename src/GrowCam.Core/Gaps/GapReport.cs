using System.Globalization;
using System.Text.Json;
using GrowCam.Core.Ingest;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Gaps;

/// <summary>A light day with fewer photos than expected.</summary>
public sealed record Gap(string Tent, DateOnly Day, int Photos, int Expected, int Failed, bool Newest)
{
    public override string ToString()
    {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{Tent} {Day:yyyy-MM-dd}: {Photos} of {Expected} photos");
        if (Failed > 0)
        {
            text += $", {Failed} failed capture(s)";
        }
        return Newest ? text + " (newest day, may still be in progress)" : text;
    }
}

public static class GapReport
{
    public const int ExpectedPerDay = 5;

    /// <summary>
    /// For each tent, every day from its first to its last with data that has too few photos,
    /// including days with none. The newest day may still be in progress, so it is marked.
    /// </summary>
    public static IReadOnlyList<Gap> Build(DataFolder folder, int expected = ExpectedPerDay)
    {
        var tents = new SortedDictionary<string, SortedDictionary<DateOnly, (int Ok, int Failed)>>(
            StringComparer.Ordinal);

        foreach (var entry in Archive.Files(folder, ".json"))
        {
            if (!DateOnly.TryParseExact(entry.LightDay, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day) || Status(entry.FullPath) is not { } status)
            {
                continue;
            }
            if (!tents.TryGetValue(entry.Tent, out var days))
            {
                tents[entry.Tent] = days = [];
            }
            var (ok, failed) = days.GetValueOrDefault(day);
            days[day] = status == "ok" ? (ok + 1, failed) : (ok, failed + 1);
        }

        var gaps = new List<Gap>();
        foreach (var (tent, days) in tents)
        {
            var last = days.Keys.Last();
            for (var day = days.Keys.First(); day <= last; day = day.AddDays(1))
            {
                var (ok, failed) = days.GetValueOrDefault(day);
                if (ok < expected)
                {
                    gaps.Add(new Gap(tent, day, ok, expected, failed, day == last));
                }
            }
        }
        return gaps;
    }

    /// <summary>The record's status, "" when it has none, or null when the file cannot be read.</summary>
    private static string? Status(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            return root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String
                ? status.GetString()
                : "";
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
