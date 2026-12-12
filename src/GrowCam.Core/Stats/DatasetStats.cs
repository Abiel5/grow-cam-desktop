using System.Text;
using GrowCam.Core.Data;

namespace GrowCam.Core.Stats;

public sealed record DayStats(string LightDay, long Photos, long Failed, long Bad, long Labeled, long Unlabeled);

public static class DatasetStats
{
    public static IReadOnlyList<DayStats> PerDay(Dataset dataset)
    {
        var queued = dataset.Photos.Queue()
            .GroupBy(photo => photo.LightDay)
            .ToDictionary(group => group.Key, group => group.LongCount());

        // COALESCE keeps every count a number, even for a day with no marks at all.
        const string sql = """
            SELECT p.light_day AS day,
                   COALESCE(SUM(p.status = 'ok'), 0)     AS photos,
                   COALESCE(SUM(p.status = 'failed'), 0) AS failed,
                   COALESCE(SUM(p.status = 'ok' AND COALESCE(p.usable, '') = 'bad'), 0) AS bad,
                   COALESCE(SUM(EXISTS (SELECT 1 FROM current_labels c
                                        WHERE c.photo_id = p.photo_id AND c.kind = 'health')), 0) AS labeled
            FROM photos p GROUP BY p.light_day ORDER BY p.light_day
            """;
        return dataset.Connection.Query(sql, reader =>
        {
            var day = reader.Text("day");
            return new DayStats(day, reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3),
                reader.GetInt64(4), queued.GetValueOrDefault(day));
        });
    }

    public static string Table(IReadOnlyList<DayStats> days)
    {
        if (days.Count == 0)
        {
            return "no photos in the dataset";
        }
        var text = new StringBuilder();
        text.Append($"{"light day",-12}{"photos",8}{"failed",8}{"bad",6}{"labeled",9}{"to label",10}");
        var total = new DayStats("total", days.Sum(d => d.Photos), days.Sum(d => d.Failed), days.Sum(d => d.Bad),
            days.Sum(d => d.Labeled), days.Sum(d => d.Unlabeled));
        foreach (var d in days.Append(total))
        {
            text.Append('\n')
                .Append($"{d.LightDay,-12}{d.Photos,8}{d.Failed,8}{d.Bad,6}{d.Labeled,9}{d.Unlabeled,10}");
        }
        return text.ToString();
    }
}
