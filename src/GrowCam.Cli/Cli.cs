using System.Globalization;
using System.Text;
using System.Text.Json;
using GrowCam.Core;
using GrowCam.Core.Backup;
using GrowCam.Core.Context;
using GrowCam.Core.Data;
using GrowCam.Core.Export;
using GrowCam.Core.Gaps;
using GrowCam.Core.Imaging;
using GrowCam.Core.Ingest;
using GrowCam.Core.Measuring;
using GrowCam.Core.Settings;
using GrowCam.Core.Stats;
using GrowCam.Core.Sync;

namespace GrowCam.Cli;

/// <summary>The outside world, replaced in tests.</summary>
public sealed record CliEnvironment(
    string? SystemDrive,
    Func<string, IRemote> Remote,
    Func<IRemoteQuery> RemoteQuery)
{
    public static CliEnvironment Real { get; } =
        new(SystemDriveGuard.Current, host => new SshRemote(host), () => new SshSqliteQuery());
}

/// <summary>Exit codes: 0 success, 1 a handled failure, 2 bad arguments.</summary>
public static class Cli
{
    private const string Usage = """
        usage: growcam <command> [options]

          init | ingest | rebuild | backup | stats       [--root DIR]
          export                                         [--root DIR] [--out FILE]
          sync           [--root DIR] [--dry-run] [--json] [--host NAME] [--expected N] [--no-ingest]
          context        --day YYYY-MM-DD                [--root DIR]
          measure        [--again]                       [--root DIR]
          trends                                         [--root DIR]
          sharpness      [--crop x0,y0,x1,y1] [--best]   photos...
          color-stats    [--crop x0,y0,x1,y1]            photos...

        The data folder is D:\grow-cam unless --root says otherwise.
        """;

    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error,
        CliEnvironment? environment = null)
    {
        if (args is ["--help"] or ["-h"] or ["help"])
        {
            output.WriteLine(Usage);
            return 0;
        }
        try
        {
            var line = CommandLine.Parse(args);
            var world = environment ?? CliEnvironment.Real;
            return line.Command switch
            {
                "sharpness" => SharpnessCommand(line, output, error),
                "color-stats" => ColorStatsCommand(line, output, error),
                "sync" => SyncCommand(line, world, output, error),
                _ => DatasetCommand(line, world, output, error),
            };
        }
        catch (UsageException problem)
        {
            error.WriteLine($"error: {problem.Message}");
            error.WriteLine(Usage);
            return 2;
        }
        catch (Exception problem) when (problem is GrowCamException or IOException or UnauthorizedAccessException
                                            or Microsoft.Data.Sqlite.SqliteException)
        {
            error.WriteLine($"error: {problem.Message}");
            return 1;
        }
    }

    private static DataFolder OpenFolder(CommandLine line, CliEnvironment world)
    {
        var folder = DataFolder.Open(line.Value("--root") ?? DataFolder.DefaultRoot);
        SystemDriveGuard.Check(folder.Root, world.SystemDrive);
        return folder;
    }

    private static int DatasetCommand(CommandLine line, CliEnvironment world, TextWriter output, TextWriter error)
    {
        DateOnly day = default;
        if (line.Command == "context")
        {
            var text = line.Value("--day") ?? throw new UsageException("context needs --day");
            if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
            {
                throw new UsageException("--day must be a date like 2026-12-02");
            }
        }

        var folder = OpenFolder(line, world);
        switch (line.Command)
        {
            case "init":
                Dataset.Initialize(folder);
                output.WriteLine($"dataset ready at {folder.DatabasePath}");
                break;
            case "ingest":
                Report(Ingester.Ingest(folder), output);
                break;
            case "rebuild":
                Report(Ingester.Rebuild(folder), output);
                break;
            case "backup":
                output.WriteLine($"backup written to {DatasetBackup.Create(folder)}");
                break;
            case "stats":
                using (var dataset = Dataset.Open(folder))
                {
                    output.Write(DatasetStats.Table(DatasetStats.PerDay(dataset)) + "\n");
                }
                break;
            case "export":
                Export(folder, line.Value("--out"), output, error);
                break;
            case "measure":
                var measured = Measurer.Run(folder, line.Has("--again"));
                output.WriteLine(measured.Summary);
                foreach (var problem in measured.Problems)
                {
                    output.WriteLine($"  problem: {problem}");
                }
                break;
            case "trends":
                PrintTrends(Trends.Series(folder), output);
                break;
            case "context":
                var data = new ContextService(folder, world.RemoteQuery()).Get(day);
                output.WriteLine(JsonSerializer.Serialize(data,
                    new JsonSerializerOptions(ContextService.Json) { WriteIndented = true }));
                break;
        }
        return 0;
    }

    private static void PrintTrends(IReadOnlyList<PlantSeries> series, TextWriter output)
    {
        if (series.Count == 0)
        {
            output.WriteLine("no plant areas yet: draw them in the app (P)");
            return;
        }
        foreach (var plant in series)
        {
            var from = PhotoTime(plant.Area.FromTs);
            output.WriteLine($"\n{plant.Area.TentId} {plant.Area.Name}, areas from {from}"
                             + (plant.Until is { } until ? $" to {PhotoTime(until)}" : ""));
            if (plant.Points.Count == 0)
            {
                output.WriteLine("  not measured yet");
                continue;
            }
            output.WriteLine($"  {"light day",-12}{"canopy",8}{"yellow",8}");
            foreach (var day in Trends.Daily(plant.Points))
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  {day.LightDay,-12}{day.Canopy * 100,7:0.0}%{day.Yellow * 100,7:0.0}%{(day.Flagged ? "  flagged" : "")}"));
            }
            foreach (var point in plant.Points.Where(p => p.IsFlagged))
            {
                output.WriteLine($"  {PhotoTime(point.Ts)}  {point.PhotoId}: {string.Join("; ", point.Flags)}");
            }
        }
    }

    private static string PhotoTime(double ts) => DateTimeOffset.FromUnixTimeMilliseconds((long)(ts * 1000))
        .ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static void Report(IngestResult result, TextWriter output)
    {
        output.WriteLine(result.Summary);
        foreach (var problem in result.Problems)
        {
            output.WriteLine($"  problem: {problem}");
        }
    }

    private static void Export(DataFolder folder, string? file, TextWriter output, TextWriter error)
    {
        using var dataset = Dataset.Open(folder);
        var rows = TrainingExport.Rows(dataset, folder);
        if (file is null)
        {
            TrainingExport.WriteCsv(rows, output);
        }
        else
        {
            using var writer = new StreamWriter(file, append: false, new UTF8Encoding(false));
            TrainingExport.WriteCsv(rows, writer);
        }
        error.WriteLine($"{rows.Count} rows exported");
    }

    private static int SyncCommand(CommandLine line, CliEnvironment world, TextWriter output, TextWriter error)
    {
        var expected = GapReport.ExpectedPerDay;
        if (line.Value("--expected") is { } text
            && !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out expected))
        {
            throw new UsageException("--expected must be a whole number");
        }
        var options = new SyncOptions(line.Has("--dry-run"), !line.Has("--no-ingest"), expected);
        var json = line.Has("--json");

        void Emit(object value) => output.WriteLine(JsonSerializer.Serialize(value, ContextService.Json));
        Action<string> log = json
            ? message => Emit(new { Event = "log", Message = message.Trim() })
            : output.WriteLine;

        SyncReport report;
        try
        {
            var folder = OpenFolder(line, world);
            report = SyncSession.Run(world.Remote(line.Value("--host") ?? SshRemote.DefaultHost), folder, options, log);
        }
        catch (Exception problem) when (json && problem is GrowCamException or IOException
                                            or UnauthorizedAccessException)
        {
            Emit(new { Event = "result", Ok = false, Error = problem.Message });
            return 1;
        }

        var summary = report.Summary;
        if (json)
        {
            Emit(new
            {
                Event = "result",
                Ok = summary.Errors.Count == 0,
                options.DryRun,
                summary.Waiting,
                summary.Copied,
                summary.Verified,
                summary.Deleted,
                summary.Skipped,
                summary.Would,
                summary.Errors,
                report.Ingest,
                report.Backup,
                Measured = report.Measure?.Photos,
                Gaps = report.Gaps.Select(gap => gap.ToString()),
            });
        }
        else
        {
            PrintSync(report, options.DryRun, output);
        }
        return summary.Errors.Count == 0 ? 0 : 1;
    }

    private static void PrintSync(SyncReport report, bool dryRun, TextWriter output)
    {
        var summary = report.Summary;
        output.WriteLine("\nSummary" + (dryRun ? " (dry run, nothing changed)" : ""));
        if (dryRun)
        {
            foreach (var step in summary.Would)
            {
                output.WriteLine($"  would {step}");
            }
        }
        output.WriteLine($"  copied {summary.Copied}, verified {summary.Verified}, deleted from Pi {summary.Deleted}, "
                         + $"already archived {summary.Skipped}, errors {summary.Errors.Count}");
        foreach (var problem in summary.Errors)
        {
            output.WriteLine($"  error: {problem}");
        }
        if (report.Ingest is { } ingest)
        {
            output.Write("\ningest: ");
            Report(ingest, output);
        }
        if (report.Backup is { } backup)
        {
            output.WriteLine($"backup: {backup}");
        }
        if (report.Measure is { } measure)
        {
            output.WriteLine($"plants: {measure.Summary}");
        }
        output.WriteLine(report.Gaps.Count > 0 ? "\nGap report:" : "\nGap report: no gaps");
        foreach (var gap in report.Gaps)
        {
            output.WriteLine($"  {gap}");
        }
    }

    private static Crop CropOption(CommandLine line, Crop fallback)
    {
        try
        {
            return line.Value("--crop") is { } text ? Crop.Parse(text) : fallback;
        }
        catch (FormatException problem)
        {
            throw new UsageException(problem.Message);
        }
    }

    /// <summary>Loads each photo in turn; one that cannot be read is reported and skipped.</summary>
    private static List<(string Path, T Value)> ForEachPhoto<T>(CommandLine line, TextWriter error,
        Func<RasterImage, T> measure)
    {
        var rows = new List<(string, T)>();
        foreach (var path in line.Files)
        {
            try
            {
                rows.Add((path, measure(RasterImage.Load(path))));
            }
            catch (Exception problem) when (problem is GrowCamException or IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"skipped {path}: {problem.Message}");
            }
        }
        return rows;
    }

    private static int SharpnessCommand(CommandLine line, TextWriter output, TextWriter error)
    {
        var crop = CropOption(line, Crop.Middle);
        var rows = ForEachPhoto(line, error,
            image => (Score: Sharpness.Score(image, crop), Size: (image.Width, image.Height)));
        if (rows.Count == 0)
        {
            return 1;
        }
        if (rows.Select(row => row.Value.Size).Distinct().Count() > 1)
        {
            error.WriteLine("warning: photos have different sizes, so their scores are not comparable");
        }
        var best = rows.MaxBy(row => row.Value.Score);
        if (line.Has("--best"))
        {
            output.WriteLine(best.Path);
            return 0;
        }
        foreach (var (path, value) in rows)
        {
            var mark = value.Score == best.Value.Score && rows.Count > 1 ? "  <- sharpest" : "";
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{value.Score,10:F1}  {Path.GetFileName(path)}{mark}"));
        }
        return 0;
    }

    private static int ColorStatsCommand(CommandLine line, TextWriter output, TextWriter error)
    {
        var crop = CropOption(line, Crop.Full);
        var rows = ForEachPhoto(line, error, image => ColorStats.Measure(image, crop));
        if (rows.Count == 0)
        {
            return 1;
        }

        void Row(string name, ColorMeasure m) => output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{name,-40} {m.Luma,8:F2} {m.Red,8:F4} {m.Blue,8:F4}"));

        output.WriteLine($"{"photo",-40} {"luma",8} {"R share",8} {"B share",8}");
        foreach (var (path, value) in rows)
        {
            var name = Path.GetFileName(path);
            Row(name.Length > 40 ? name[..40] : name, value);
        }
        if (rows.Count > 1)
        {
            var summary = ColorStats.Summarize([.. rows.Select(row => row.Value)]);
            Row("mean", summary.Mean);
            Row("spread (max - min)", summary.Spread);
        }
        return 0;
    }
}
