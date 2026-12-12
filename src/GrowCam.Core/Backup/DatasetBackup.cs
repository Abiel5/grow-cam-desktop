using System.Globalization;
using GrowCam.Core.Data;
using GrowCam.Core.Settings;
using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Backup;

/// <summary>Dated copies of the database, made with SQLite's online backup.</summary>
public static class DatasetBackup
{
    public const int Keep = 30;

    /// <summary>Writes backups\dataset-yyyy-MM-dd.db, replacing a copy from the same day.</summary>
    public static string Create(DataFolder folder, DateOnly? today = null, int keep = Keep)
    {
        var day = (today ?? DateOnly.FromDateTime(DateTime.Now)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var source = Dataset.Open(folder);

        Directory.CreateDirectory(folder.Backups);
        var destination = Path.Combine(folder.Backups, $"dataset-{day}.db");
        var part = destination + ".part";
        File.Delete(part);
        using (var copy = Dataset.Connect(part, SqliteOpenMode.ReadWriteCreate))
        {
            source.Connection.BackupDatabase(copy);
        }
        File.Move(part, destination, overwrite: true);

        var old = Directory.EnumerateFiles(folder.Backups, "dataset-*.db")
            .Where(path => path.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var path in old.Take(Math.Max(0, old.Count - keep)))
        {
            File.Delete(path);
        }
        return destination;
    }
}
