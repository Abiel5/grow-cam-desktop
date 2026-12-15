using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Data;

/// <summary>Boxes drawn on photos. A removed box is deleted, and undo puts the same row back.</summary>
public sealed class BoxRepository
{
    private const string Columns = "box_id, photo_id, kind, x, y, width, height, created_ts";

    private readonly SqliteConnection _connection;
    private readonly TimeProvider _time = TimeProvider.System;

    internal BoxRepository(SqliteConnection connection) => _connection = connection;

    /// <summary>Adds a box and returns it as stored.</summary>
    public PhotoBox Add(string photoId, BoxKind kind, BoxArea area)
    {
        if (area.X < 0 || area.Y < 0 || area.Width < 1 || area.Height < 1)
        {
            throw new GrowCamException("a box needs a size and must lie inside the photo");
        }
        var created = _time.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0;
        var id = _connection.Scalar(
            "INSERT INTO boxes (photo_id, kind, x, y, width, height, created_ts) "
            + "VALUES ($photo, $kind, $x, $y, $width, $height, $ts) RETURNING box_id",
            ("$photo", photoId), ("$kind", kind.ToText()), ("$x", area.X), ("$y", area.Y),
            ("$width", area.Width), ("$height", area.Height), ("$ts", created));
        return new PhotoBox(id, photoId, kind, area, created);
    }

    /// <summary>The boxes of one photo, oldest first.</summary>
    public IReadOnlyList<PhotoBox> Of(string photoId) => _connection.Query(
        $"SELECT {Columns} FROM boxes WHERE photo_id = $id ORDER BY box_id", Read, ("$id", photoId));

    public void Delete(long boxId) =>
        _connection.Execute("DELETE FROM boxes WHERE box_id = $id", ("$id", boxId));

    public void Restore(PhotoBox box) => _connection.Execute(
        $"INSERT INTO boxes ({Columns}) VALUES ($box, $photo, $kind, $x, $y, $width, $height, $ts)",
        ("$box", box.Id), ("$photo", box.PhotoId), ("$kind", box.Kind.ToText()), ("$x", box.Area.X),
        ("$y", box.Area.Y), ("$width", box.Area.Width), ("$height", box.Area.Height), ("$ts", box.CreatedTs));

    private static PhotoBox Read(SqliteDataReader reader) => new(
        reader.GetInt64(0), reader.GetString(1), LabelText.ParseBoxKind(reader.GetString(2)),
        new BoxArea(reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6)),
        reader.GetDouble(7));
}
