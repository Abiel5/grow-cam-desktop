using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Data;

/// <summary>A measurement with the time and light day of its photo.</summary>
public sealed record MeasuredPhoto(Measurement Value, double Ts, string LightDay);

/// <summary>What was measured in the plant areas. Measurements can always be made again from the photos.</summary>
public sealed class MeasurementRepository
{
    private readonly SqliteConnection _connection;

    internal MeasurementRepository(SqliteConnection connection) => _connection = connection;

    /// <summary>Stores a measurement, replacing an earlier one of the same photo and area.</summary>
    public void Save(Measurement value) => _connection.Execute(
        "INSERT INTO measurements (photo_id, area_id, canopy, yellow, method, measured_ts) "
        + "VALUES ($photo, $area, $canopy, $yellow, $method, $ts) "
        + "ON CONFLICT(photo_id, area_id) DO UPDATE SET canopy = excluded.canopy, yellow = excluded.yellow, "
        + "method = excluded.method, measured_ts = excluded.measured_ts",
        ("$photo", value.PhotoId), ("$area", value.AreaId), ("$canopy", value.Canopy), ("$yellow", value.Yellow),
        ("$method", value.Method), ("$ts", value.MeasuredTs));

    /// <summary>The measurements of one photo, in the order its areas were drawn.</summary>
    public IReadOnlyList<Measurement> Of(string photoId) => _connection.Query(
        "SELECT photo_id, area_id, canopy, yellow, method, measured_ts FROM measurements "
        + "WHERE photo_id = $id ORDER BY area_id", Read, ("$id", photoId));

    /// <summary>Everything measured in one area, oldest photo first.</summary>
    public IReadOnlyList<MeasuredPhoto> ForArea(long areaId) => _connection.Query(
        "SELECT m.photo_id, m.area_id, m.canopy, m.yellow, m.method, m.measured_ts, p.ts, p.light_day "
        + "FROM measurements m JOIN photos p ON p.photo_id = m.photo_id "
        + "WHERE m.area_id = $id ORDER BY p.ts",
        reader => new MeasuredPhoto(Read(reader), reader.GetDouble(6), reader.GetString(7)), ("$id", areaId));

    /// <summary>Whether a photo's area was measured with this method.</summary>
    public bool Has(string photoId, long areaId, int method) => _connection.Scalar(
        "SELECT COUNT(*) FROM measurements WHERE photo_id = $photo AND area_id = $area AND method = $method",
        ("$photo", photoId), ("$area", areaId), ("$method", method)) > 0;

    /// <summary>Removes measurements whose photo is gone, as after a rebuild.</summary>
    public int DeleteOrphans() => _connection.Execute(
        "DELETE FROM measurements WHERE photo_id NOT IN (SELECT photo_id FROM photos)");

    private static Measurement Read(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetInt64(1), reader.GetDouble(2), reader.GetDouble(3), reader.GetInt32(4),
        reader.GetDouble(5));
}
