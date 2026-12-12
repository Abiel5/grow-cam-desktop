using System.Text.Json;
using System.Text.Json.Nodes;
using GrowCam.Core.Context;
using GrowCam.Core.Data;
using GrowCam.Core.Export;
using GrowCam.Core.Gaps;
using GrowCam.Core.Imaging;
using GrowCam.Core.Ingest;
using GrowCam.Core.Labeling;
using GrowCam.Core.Stats;
using GrowCam.Core.Sync;
using Microsoft.Data.Sqlite;

namespace GrowCam.Tests;

/// <summary>The same inputs must give the answers the earlier Python tools gave.</summary>
public sealed class GoldenDatasetTests : IDisposable
{
    private static readonly JsonSerializerOptions Snake = ContextService.Json;

    private readonly TempData _data = new();
    private readonly IngestResult _first;
    private readonly IngestResult _second;

    public GoldenDatasetTests()
    {
        Golden.CopyTree(Golden.Path("archive"), _data.Folder.Archive);
        _first = Ingester.Ingest(_data.Folder);
        _second = Ingester.Ingest(_data.Folder);
    }

    public void Dispose() => _data.Dispose();

    private void ApplyOperations()
    {
        using var dataset = _data.Open();
        foreach (var operation in JsonNode.Parse(File.ReadAllText(Golden.Path("operations.json")))!.AsArray())
        {
            var photo = (string)operation!["photo_id"]!;
            var value = (string)operation["value"]!;
            if ((string)operation["op"]! == "label")
            {
                dataset.Labels.Add(photo, LabelText.ParseKind((string)operation["kind"]!), value);
            }
            else
            {
                dataset.Photos.SetUsable(photo, value);
            }
        }
    }

    [Fact]
    public void Ingest()
    {
        var expected = Golden.Json("ingest.json");
        foreach (var (name, result) in new[] { ("first", _first), ("second", _second) })
        {
            var want = expected[name]!;
            Assert.Equal(((int)want["added"]!, (int)want["updated"]!, (int)want["bad"]!),
                (result.Added, result.Updated, result.Bad));
            var problems = want["problems"]!.AsArray().Select(p => (string)p!).ToList();
            Assert.Equal(problems.Count, result.Problems.Count);
            foreach (var (wanted, got) in problems.Zip(result.Problems))
            {
                if (wanted.Contains("bad_syntax"))
                {
                    // The wording of a parse error is the parser's own.
                    Assert.StartsWith(wanted[..(wanted.IndexOf(": ", StringComparison.Ordinal) + 2)], got);
                }
                else
                {
                    Assert.Equal(wanted, got);
                }
            }
        }
    }

    [Fact]
    public void PhotosTable()
    {
        ApplyOperations();
        var rows = new List<Dictionary<string, object?>>();
        using (var connection = new SqliteConnection($"Data Source={_data.Folder.DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM photos ORDER BY photo_id";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var row = new Dictionary<string, object?>();
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    if (reader.GetName(i) != "ingested_ts")
                    {
                        row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    }
                }
                rows.Add(row);
            }
        }
        var expected = Golden.Json("photos.json").AsArray();
        Assert.Equal(expected.Count, rows.Count);
        foreach (var (want, got) in expected.Zip(rows))
        {
            Golden.Same(want, got);
        }
    }

    [Fact]
    public void QueueStatsAndExport()
    {
        ApplyOperations();
        using var dataset = _data.Open();

        var queue = Golden.Json("queue.json");
        static IEnumerable<string> Ids(IReadOnlyList<Photo> photos) => photos.Select(p => p.PhotoId);
        Golden.Same(queue["all"], Ids(dataset.Photos.Queue()));
        Golden.Same(queue["dark"], Ids(dataset.Photos.Queue(darkOnly: true)));
        foreach (var (day, ids) in queue["days"]!.AsObject())
        {
            Golden.Same(ids, Ids(dataset.Photos.Queue(day)));
        }

        var stats = DatasetStats.PerDay(dataset);
        Golden.Same(Golden.Json("stats.json"), stats, Snake);
        Assert.Equal(Golden.Text("stats.txt"), DatasetStats.Table(stats) + "\n");

        var csv = new StringWriter();
        TrainingExport.WriteCsv(TrainingExport.Rows(dataset, _data.Folder), csv);
        var lines = csv.ToString().Split('\n').Select(line => Golden.Portable(line, _data.Root));
        Assert.Equal(Golden.Text("export.csv"), string.Join('\n', lines));
    }

    [Fact]
    public void ViewsComparisonsDayCountsAndGaps()
    {
        ApplyOperations();
        var service = new LabelingService(_data.Folder);
        var expected = Golden.Json("views.json").AsObject();
        var photos = service.Photos(PhotoFilter.Everything).Photos;
        Assert.Equal(expected.Count, photos.Count);
        foreach (var view in photos)
        {
            Golden.Same(expected[view.PhotoId], new
            {
                view.PhotoId,
                view.TentId,
                view.Ts,
                view.LightDay,
                view.LightSeen,
                view.Brightness,
                view.Usable,
                view.Health,
                view.StressType,
                view.OldDamage,
                view.Note,
                Compare = service.Compare(view.PhotoId)
                    .Select(c => new { c.DaysBack, c.Photo.PhotoId, c.Photo.LightDay, c.Photo.Ts }),
            }, Snake);
        }

        foreach (var (day, count) in Golden.Json("bulk.json").AsObject())
        {
            Assert.Equal((int)count!, service.BulkCount(day));
        }
        foreach (var (perDay, gaps) in Golden.Json("gaps.json").AsObject())
        {
            Golden.Same(gaps, GapReport.Build(_data.Folder, int.Parse(perDay)).Select(g => g.ToString()));
        }
    }
}

public sealed class GoldenContextTests : IDisposable
{
    private readonly TempData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class RecordedPi : IRemoteQuery
    {
        public List<string> Calls { get; } = [];

        public string Query(string sql)
        {
            Calls.Add(sql);
            var expected = Golden.Json("context.json");
            if (sql.Contains("sqlite_master"))
            {
                return """[{"name":"sensor_readings"},{"name":"dosing_events"},{"name":"events"}]""";
            }
            var part = sql.Contains("FROM sensor_readings") ? "sensors"
                : sql.Contains("FROM dosing_events") ? "doses" : "events";
            return expected[part]!.ToJsonString();
        }
    }

    [Fact]
    public void TheQueriesAndTheCachedShapeMatch()
    {
        var pi = new RecordedPi();
        var service = new ContextService(_data.Folder, pi);
        var day = new DateOnly(2026, 12, 2);
        var data = service.Get(day);
        var (start, end) = service.Window(day);

        var expected = Golden.Json("context-sql.json");
        Assert.Equal((int)expected["window_seconds"]!, end - start);
        Golden.Same(expected["queries"], pi.Calls.Select(q => q
            .Replace((start - 86400).ToString(), "{t0_prev}")
            .Replace(start.ToString(), "{t0}")
            .Replace(end.ToString(), "{t1}")));
        Golden.Same(Golden.Json("context.json"), data, ContextService.Json);
    }
}

public sealed class GoldenSyncTests : IDisposable
{
    private readonly TempData _data = new(initialize: false);

    public void Dispose() => _data.Dispose();

    [Theory]
    [InlineData("dry_run", true)]
    [InlineData("real", false)]
    public void TheSyncDoesWhatThePythonSyncDid(string name, bool dryRun)
    {
        var outbox = Path.Combine(_data.Base, "outbox");
        Golden.CopyTree(Golden.Path("outbox"), outbox);
        Golden.CopyTree(Golden.Path("sync-archive"), _data.Folder.Archive);
        var pi = new FolderRemote(outbox);
        var log = new List<string>();

        var summary = new SyncEngine(pi, _data.Folder).Run(dryRun, log.Add);

        var expected = Golden.Json("sync.json")[name]!;
        var want = expected["summary"]!;
        Assert.Equal(
            ((int)want["copied"]!, (int)want["verified"]!, (int)want["deleted"]!, (int)want["skipped"]!,
                (int)want["waiting"]!),
            (summary.Copied, summary.Verified, summary.Deleted, summary.Skipped, summary.Waiting));
        Golden.Same(want["would"], summary.Would.Select(line => Golden.Portable(line, _data.Root)));

        var errors = want["errors"]!.AsArray().Select(e => (string)e!).ToList();
        Assert.Equal(errors.Count, summary.Errors.Count);
        foreach (var (wanted, got) in errors.Zip(summary.Errors))
        {
            var parse = wanted.IndexOf(" (Expecting", StringComparison.Ordinal);
            if (parse < 0)
            {
                Assert.Equal(wanted, got);
            }
            else
            {
                Assert.StartsWith(wanted[..parse], got);
                Assert.EndsWith("; left on the Pi", got);
            }
        }
        Golden.Same(expected["log"], log);
        Golden.Same(expected["deleted"], pi.Deleted);
        Golden.Same(expected["outbox"], pi.Names());
        Golden.Same(expected["archive"], _data.ArchivedFiles());
    }
}

public sealed class GoldenImageTests : IDisposable
{
    private readonly TempData _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public void SharpnessAndColorScores()
    {
        var expected = Golden.Json("scores.json");
        var crops = expected["crops"]!.AsObject().ToDictionary(
            crop => crop.Key,
            crop =>
            {
                var c = crop.Value!.AsArray().Select(v => (double)v!).ToArray();
                return new Crop(c[0], c[1], c[2], c[3]);
            });

        foreach (var (file, scores) in expected["images"]!.AsObject())
        {
            var image = RasterImage.Load(Golden.Path("images", file));
            // PNG is lossless, so the numbers must agree; two JPEG decoders may differ a little.
            var tolerance = file.EndsWith(".png") ? 1e-9 : 0.02;
            foreach (var (name, crop) in crops)
            {
                Near((double)scores!["sharpness"]![name]!, Sharpness.Score(image, crop), tolerance, $"{file} {name}");
                var color = ColorStats.Measure(image, crop);
                var want = scores["color"]![name]!;
                Near((double)want["luma"]!, color.Luma, tolerance, $"{file} {name} luma");
                Near((double)want["red"]!, color.Red, tolerance, $"{file} {name} red");
                Near((double)want["blue"]!, color.Blue, tolerance, $"{file} {name} blue");
            }
        }
    }

    private static void Near(double expected, double actual, double relative, string what) =>
        Assert.True(Math.Abs(expected - actual) <= relative * Math.Max(1e-9, Math.Abs(expected)),
            $"{what}: expected {expected}, got {actual}");

    [Fact]
    public void CachedViewSizes()
    {
        var files = new PhotoFiles(_data.Folder);
        var index = 0;
        foreach (var entry in Golden.Json("thumb-sizes.json").AsArray())
        {
            var (width, height) = ((int)entry!["source"]![0]!, (int)entry["source"]![1]!);
            var id = $"big_{index++}";
            _data.Add(id, photo: Pictures.Jpeg(width, height));
            foreach (var (key, size) in new[] { ("thumb", ViewSize.Thumb), ("large", ViewSize.Large) })
            {
                var image = RasterImage.Load(files.Reduced(id, $"big/{TempData.Day1}/{id}.jpg", size));
                Assert.Equal(((int)entry[key]![0]!, (int)entry[key]![1]!), (image.Width, image.Height));
            }
        }
    }
}
