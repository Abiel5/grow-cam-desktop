using GrowCam.Core.Data;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Export;

public sealed record TrainingRow(string Path, string Label, string LightDay);

/// <summary>The list the training code reads: usable photos with a decided health label.</summary>
public static class TrainingExport
{
    public static IReadOnlyList<TrainingRow> Rows(Dataset dataset, DataFolder folder)
    {
        const string sql = """
            SELECT p.file, c.value AS label, p.light_day
            FROM photos p JOIN current_labels c ON c.photo_id = p.photo_id AND c.kind = 'health'
            WHERE p.status = 'ok' AND (p.usable IS NULL OR p.usable != 'bad')
              AND c.value IN ('healthy', 'stressed')
            ORDER BY p.ts
            """;
        return dataset.Connection.Query(sql, reader => new TrainingRow(
            folder.ArchivePath(reader.Text("file")), reader.Text("label"), reader.Text("light_day")));
    }

    /// <summary>Writes CSV with "\n" line endings, whatever the platform.</summary>
    public static void WriteCsv(IEnumerable<TrainingRow> rows, TextWriter output)
    {
        output.Write("path,label,light_day\n");
        foreach (var row in rows)
        {
            output.Write($"{Quote(row.Path)},{Quote(row.Label)},{Quote(row.LightDay)}\n");
        }
    }

    private static string Quote(string field) => field.AsSpan().IndexOfAny(",\"\r\n") < 0
        ? field
        : $"\"{field.Replace("\"", "\"\"")}\"";
}
