using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Data;

/// <summary>The plant areas of each tent. See <see cref="PlantArea"/> for how sets apply to photos.</summary>
public sealed class PlantAreaRepository
{
    private const string Columns = "area_id, tent_id, name, x, y, width, height, from_ts, created_ts";

    private readonly SqliteConnection _connection;
    private readonly TimeProvider _time = TimeProvider.System;

    internal PlantAreaRepository(SqliteConnection connection) => _connection = connection;

    /// <summary>Adds an area to the set that starts at <paramref name="fromTs"/>.</summary>
    public PlantArea Add(string tentId, string name, BoxArea area, double fromTs)
    {
        if (area.X < 0 || area.Y < 0 || area.Width < 1 || area.Height < 1)
        {
            throw new GrowCamException("a plant area needs a size and must lie inside the photo");
        }
        var created = _time.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0;
        var id = _connection.Scalar(
            "INSERT INTO plant_areas (tent_id, name, x, y, width, height, from_ts, created_ts) "
            + "VALUES ($tent, $name, $x, $y, $width, $height, $from, $ts) RETURNING area_id",
            ("$tent", tentId), ("$name", name), ("$x", area.X), ("$y", area.Y), ("$width", area.Width),
            ("$height", area.Height), ("$from", fromTs), ("$ts", created));
        return new PlantArea(id, tentId, name, area, fromTs, created);
    }

    /// <summary>The set that applies to a photo of this tent taken at <paramref name="ts"/>, in the order drawn.</summary>
    public IReadOnlyList<PlantArea> InEffect(string tentId, double ts) => _connection.Query(
        $"SELECT {Columns} FROM plant_areas WHERE tent_id = $tent AND from_ts = "
        + "(SELECT MAX(from_ts) FROM plant_areas WHERE tent_id = $tent AND from_ts <= $ts) ORDER BY area_id",
        Read, ("$tent", tentId), ("$ts", ts));

    /// <summary>Every area of every tent, by tent, set and the order drawn.</summary>
    public IReadOnlyList<PlantArea> All() => _connection.Query(
        $"SELECT {Columns} FROM plant_areas ORDER BY tent_id, from_ts, area_id", Read);

    /// <summary>When the next set of the tent starts after this one, if there is one.</summary>
    public double? NextSetAfter(string tentId, double fromTs)
    {
        var next = _connection.Query(
            "SELECT MIN(from_ts) AS next FROM plant_areas WHERE tent_id = $tent AND from_ts > $from",
            reader => reader.DoubleOrNull("next"), ("$tent", tentId), ("$from", fromTs));
        return next.Count == 0 ? null : next[0];
    }

    /// <summary>Removes an area and what was measured in it.</summary>
    public void Delete(long areaId)
    {
        _connection.Execute("DELETE FROM measurements WHERE area_id = $id", ("$id", areaId));
        _connection.Execute("DELETE FROM plant_areas WHERE area_id = $id", ("$id", areaId));
    }

    private static PlantArea Read(SqliteDataReader reader) => new(
        reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
        new BoxArea(reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6)),
        reader.GetDouble(7), reader.GetDouble(8));
}
