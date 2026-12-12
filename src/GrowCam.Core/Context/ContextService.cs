using System.Globalization;
using System.Text.Json;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Context;

/// <summary>
/// Sensors (30-minute averages), doses and events for one light day, from local noon to the next.
/// Results are cached: days older than two days for good, newer ones for an hour.
/// </summary>
public sealed class ContextService
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly DataFolder _folder;
    private readonly IRemoteQuery _remote;
    private readonly TimeProvider _time;

    public ContextService(DataFolder folder, IRemoteQuery remote, TimeProvider? time = null)
    {
        _folder = folder;
        _remote = remote;
        _time = time ?? TimeProvider.System;
    }

    public static DateOnly ParseDay(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : throw new GrowCamException("bad day");

    public ContextData Get(DateOnly day)
    {
        var text = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var cache = Path.Combine(_folder.Cache, $"context-{text}.json");
        if (ReadCache(cache, day) is { } cached)
        {
            return cached;
        }
        var data = Fetch(day);
        Directory.CreateDirectory(_folder.Cache);
        var part = cache + ".part";
        File.WriteAllText(part, JsonSerializer.Serialize(data, Json));
        File.Move(part, cache, overwrite: true);
        return data;
    }

    /// <summary>Epoch seconds from noon (local) on the day to 24 hours later.</summary>
    public (long Start, long End) Window(DateOnly day)
    {
        var noon = day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Unspecified);
        var start = new DateTimeOffset(noon, _time.LocalTimeZone.GetUtcOffset(noon)).ToUnixTimeSeconds();
        return (start, start + 86400);
    }

    private ContextData? ReadCache(string path, DateOnly day)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        var age = _time.GetLocalNow().DateTime - day.ToDateTime(TimeOnly.MinValue);
        var written = File.GetLastWriteTimeUtc(path);
        if (age <= TimeSpan.FromDays(2) && _time.GetUtcNow().UtcDateTime - written >= TimeSpan.FromHours(1))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<ContextData>(File.ReadAllText(path), Json);
        }
        catch (JsonException)
        {
            return null; // fetched again and rewritten
        }
    }

    // Only SELECT statements, with bounds built from numbers, never from typed text.
    private ContextData Fetch(DateOnly day)
    {
        var (start, end) = Window(day);
        var tables = Rows<TableName>("SELECT name FROM sqlite_master WHERE type='table'")
            .Select(table => table.Name)
            .ToHashSet(StringComparer.Ordinal);

        IReadOnlyList<SensorSample> sensors = [];
        IReadOnlyList<Dose> doses = [];
        IReadOnlyList<GrowEvent>? events = null;

        if (tables.Contains("sensor_readings"))
        {
            sensors = Rows<SensorSample>(string.Create(CultureInfo.InvariantCulture,
                $"SELECT CAST(ts/1800 AS INTEGER)*1800 AS ts, ROUND(AVG(NULLIF(ph,-1)),2) AS ph, ROUND(AVG(NULLIF(ec,-1)),0) AS ec, ROUND(AVG(NULLIF(water_temp_f,-1)),1) AS water_temp_f, ROUND(AVG(NULLIF(air_temp_f,-1)),1) AS air_temp_f, ROUND(AVG(NULLIF(air_humidity,-1)),1) AS air_humidity FROM sensor_readings WHERE ts >= {start} AND ts < {end} GROUP BY 1 ORDER BY 1"));
        }
        if (tables.Contains("dosing_events"))
        {
            doses = Rows<Dose>(string.Create(CultureInfo.InvariantCulture,
                $"SELECT ts, pump_id, volume_ml, grow_stage, ph_before FROM dosing_events WHERE ts >= {start} AND ts < {end} ORDER BY ts"));
        }
        if (tables.Contains("events"))
        {
            events = Rows<GrowEvent>(string.Create(CultureInfo.InvariantCulture,
                $"SELECT ts, type, tent_id, data, note FROM events WHERE ts >= {start - 86400} AND ts < {end} ORDER BY ts"));
        }
        return new ContextData(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), sensors, doses, events);
    }

    private sealed record TableName(string Name);

    private List<T> Rows<T>(string sql)
    {
        var output = _remote.Query(sql);
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize<List<T>>(output, Json) ?? [];
        }
        catch (JsonException error)
        {
            throw new GrowCamException($"could not read the Pi's answer: {error.Message}", error);
        }
    }
}
