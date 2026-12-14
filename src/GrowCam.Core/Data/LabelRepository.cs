using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Data;

/// <summary>Labels are only ever added, so history is kept and the latest row wins.</summary>
public sealed class LabelRepository
{
    private readonly SqliteConnection _connection;
    private readonly TimeProvider _time = TimeProvider.System;

    internal LabelRepository(SqliteConnection connection) => _connection = connection;

    /// <summary>Adds a label and returns its row ID.</summary>
    public long Add(string photoId, LabelKind kind, string value, LabelSource source = LabelSource.Single)
    {
        LabelText.CheckValue(kind, value);
        return _connection.Scalar(
            "INSERT INTO labels (photo_id, kind, value, labeled_ts, source) "
            + "VALUES ($id, $kind, $value, $ts, $source) RETURNING label_id",
            ("$id", photoId), ("$kind", kind.ToText()), ("$value", value),
            ("$ts", _time.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0), ("$source", source.ToText()));
    }

    /// <summary>The current value of each kind of label on one photo.</summary>
    public IReadOnlyDictionary<LabelKind, string> Current(string photoId) => _connection
        .Query("SELECT kind, value FROM current_labels WHERE photo_id = $id",
            reader => (Kind: reader.Text("kind"), Value: reader.Text("value")), ("$id", photoId))
        .ToDictionary(row => LabelText.ParseKind(row.Kind), row => row.Value);

    /// <summary>Takes a kind of label off a photo, history and all, and returns what was there.</summary>
    public IReadOnlyList<LabelRow> Remove(string photoId, LabelKind kind)
    {
        var rows = _connection.Query(
            "SELECT label_id, photo_id, kind, value, labeled_ts, source FROM labels "
            + "WHERE photo_id = $id AND kind = $kind",
            reader => new LabelRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetDouble(4), reader.GetString(5)),
            ("$id", photoId), ("$kind", kind.ToText()));
        foreach (var row in rows)
        {
            Delete(row.Id);
        }
        return rows;
    }

    public void Restore(LabelRow row) => _connection.Execute(
        "INSERT INTO labels (label_id, photo_id, kind, value, labeled_ts, source) "
        + "VALUES ($label, $id, $kind, $value, $ts, $source)",
        ("$label", row.Id), ("$id", row.PhotoId), ("$kind", row.Kind), ("$value", row.Value),
        ("$ts", row.LabeledTs), ("$source", row.Source));

    public void Delete(long labelId) =>
        _connection.Execute("DELETE FROM labels WHERE label_id = $id", ("$id", labelId));

    /// <summary>Runs several changes so that either all of them happen or none does.</summary>
    public void InTransaction(Action changes)
    {
        using var transaction = _connection.BeginTransaction();
        changes();
        transaction.Commit();
    }
}
