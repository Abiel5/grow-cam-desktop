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
