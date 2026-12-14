using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Data;

public sealed class PhotoRepository
{
    private const string Columns =
        "p.photo_id, p.tent_id, p.ts, p.light_day, p.file, p.status, p.light_seen, p.brightness, p.usable";

    // A photo needs a label when it was taken, was not marked bad and has no current health label.
    private const string QueueWhere = """
        p.status = 'ok'
        AND (p.usable IS NULL OR p.usable != 'bad')
        AND NOT EXISTS (SELECT 1 FROM current_labels c
                        WHERE c.photo_id = p.photo_id AND c.kind = 'health')
        """;

    private readonly SqliteConnection _connection;

    internal PhotoRepository(SqliteConnection connection) => _connection = connection;

    public Photo? Find(string photoId) => _connection.Query(
        $"SELECT {Columns} FROM photos p WHERE p.photo_id = $id", Map, ("$id", photoId)).SingleOrDefault();

    /// <summary>Photos still needing a health label, oldest first.</summary>
    public IReadOnlyList<Photo> Queue(string? lightDay = null, bool darkOnly = false)
    {
        var where = QueueWhere;
        if (lightDay is not null)
        {
            where += " AND p.light_day = $day";
        }
        if (darkOnly)
        {
            where += " AND p.light_seen = 0";
        }
        return _connection.Query($"SELECT {Columns} FROM photos p WHERE {where} ORDER BY p.ts", Map,
            ("$day", lightDay));
    }

    /// <summary>Photos that have been dealt with: a health label, or marked bad. Oldest first.</summary>
    public IReadOnlyList<Photo> Labeled(string? lightDay = null)
    {
        var where = """
            p.status = 'ok'
            AND (p.usable = 'bad' OR EXISTS (SELECT 1 FROM current_labels c
                                            WHERE c.photo_id = p.photo_id AND c.kind = 'health'))
            """;
        if (lightDay is not null)
        {
            where += " AND p.light_day = $day";
        }
        return _connection.Query($"SELECT {Columns} FROM photos p WHERE {where} ORDER BY p.ts", Map,
            ("$day", lightDay));
    }

    /// <summary>Every photo that was taken, oldest first.</summary>
    public IReadOnlyList<Photo> Taken(string? lightDay = null)
    {
        var where = "p.status = 'ok'" + (lightDay is null ? "" : " AND p.light_day = $day");
        return _connection.Query($"SELECT {Columns} FROM photos p WHERE {where} ORDER BY p.ts", Map,
            ("$day", lightDay));
    }

    /// <summary>The photo of the same tent closest to a time, if one is within the tolerance.</summary>
    public Photo? Nearest(string tentId, double ts, double toleranceSeconds) => _connection.Query(
        $"SELECT {Columns} FROM photos p WHERE p.tent_id = $tent AND p.status = 'ok' "
        + "AND ABS(p.ts - $ts) <= $tolerance ORDER BY ABS(p.ts - $ts) LIMIT 1",
        Map, ("$tent", tentId), ("$ts", ts), ("$tolerance", toleranceSeconds)).SingleOrDefault();

    public void SetUsable(string photoId, string? value)
    {
        if (value is not (null or "ok" or "bad"))
        {
            throw new GrowCamException($"unknown usable value '{value}'");
        }
        _connection.Execute("UPDATE photos SET usable = $value WHERE photo_id = $id",
            ("$value", value), ("$id", photoId));
    }

    private static Photo Map(SqliteDataReader reader) => new(
        reader.Text("photo_id"),
        reader.Text("tent_id"),
        reader.GetDouble(reader.GetOrdinal("ts")),
        reader.Text("light_day"),
        reader.TextOrNull("file"),
        reader.Text("status"),
        reader.LongOrNull("light_seen"),
        reader.DoubleOrNull("brightness"),
        reader.TextOrNull("usable"));
}
