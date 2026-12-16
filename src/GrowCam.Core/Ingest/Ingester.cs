using GrowCam.Core.Data;
using GrowCam.Core.Settings;
using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Ingest;

public sealed record IngestResult(int Added, int Updated, int Bad, IReadOnlyList<string> Problems)
{
    public string Summary => $"added {Added}, updated {Updated}, skipped {Bad}";
}

/// <summary>Loads the archive's records into the photos table.</summary>
public static class Ingester
{
    /// <summary>
    /// Safe to run any number of times. Existing rows are refreshed from the JSON, but a
    /// reviewer's "usable" mark and the first ingest time are never overwritten.
    /// </summary>
    public static IngestResult Ingest(DataFolder folder)
    {
        using var dataset = Dataset.Open(folder);
        using var transaction = dataset.Connection.BeginTransaction();
        var result = Load(folder, dataset.Connection);
        transaction.Commit();
        return result;
    }

    /// <summary>
    /// Recreates the photos table from the archive, keeping labels, boxes and "usable" marks. It runs as
    /// one transaction, so an interrupted rebuild leaves everything as it was.
    /// </summary>
    public static IngestResult Rebuild(DataFolder folder)
    {
        using var dataset = Dataset.Open(folder);
        var connection = dataset.Connection;
        connection.Execute("PRAGMA foreign_keys = OFF"); // labels briefly point at nothing
        using var transaction = connection.BeginTransaction();

        var marks = connection.Query("SELECT photo_id, usable FROM photos WHERE usable IS NOT NULL",
            reader => (Id: reader.Text("photo_id"), Value: reader.Text("usable")));
        connection.Execute("DELETE FROM photos");
        var result = Load(folder, connection);
        foreach (var (id, value) in marks)
        {
            connection.Execute("UPDATE photos SET usable = $value WHERE photo_id = $id",
                ("$value", value), ("$id", id));
        }

        var orphans = connection.Query(
            "SELECT photo_id FROM (SELECT photo_id FROM labels UNION SELECT photo_id FROM boxes) "
            + "WHERE photo_id NOT IN (SELECT photo_id FROM photos)",
            reader => reader.Text("photo_id"));
        dataset.Measurements.DeleteOrphans(); // measurements can be made again; labels cannot
        transaction.Commit();

        if (orphans.Count == 0)
        {
            return result;
        }
        var problem = $"{orphans.Count} labeled photo(s) are not in the archive: "
            + string.Join(", ", orphans.Take(5));
        return result with { Problems = [.. result.Problems, problem] };
    }

    private static IngestResult Load(DataFolder folder, SqliteConnection connection)
    {
        int added = 0, updated = 0, bad = 0;
        var problems = new List<string>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

        foreach (var entry in Archive.Files(folder, ".json"))
        {
            try
            {
                var record = PhotoRecord.Read(entry.FullPath);
                string? file = null;
                if (record.Status == "ok")
                {
                    file = $"{entry.Tent}/{entry.LightDay}/{record.FileName ?? record.PhotoId + ".jpg"}";
                    if (!File.Exists(folder.ArchivePath(file)))
                    {
                        throw new GrowCamException($"photo file {file} is missing");
                    }
                }
                var existed = connection.Scalar("SELECT COUNT(*) FROM photos WHERE photo_id = $id",
                    ("$id", record.PhotoId)) > 0;
                Upsert(connection, record, file, now);
                if (existed)
                {
                    updated++;
                }
                else
                {
                    added++;
                }
            }
            catch (Exception error) when (error is GrowCamException or IOException or UnauthorizedAccessException)
            {
                bad++;
                problems.Add($"{entry.RelativePath}: {error.Message}");
            }
        }
        return new IngestResult(added, updated, bad, problems);
    }

    private static void Upsert(SqliteConnection connection, PhotoRecord record, string? file, double now)
    {
        var values = new Dictionary<string, object?>(
            record.Fields.Select(field => KeyValuePair.Create(field.Key, (object?)field.Value)))
        {
            ["file"] = file,
            ["raw_json"] = record.RawJson,
            ["ingested_ts"] = now,
        };
        var columns = string.Join(", ", values.Keys);
        var marks = string.Join(", ", values.Keys.Select(key => "$" + key));
        var updates = string.Join(", ", values.Keys
            .Where(key => key is not ("photo_id" or "ingested_ts"))
            .Select(key => $"{key} = excluded.{key}"));
        connection.Execute(
            $"INSERT INTO photos ({columns}) VALUES ({marks}) ON CONFLICT(photo_id) DO UPDATE SET {updates}",
            [.. values.Select(value => ("$" + value.Key, value.Value))]);
    }
}
